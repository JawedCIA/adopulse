import type { z } from 'zod';

/** Header the API requires on every request that changes data (docs/SECURITY.md). */
export const ANTIFORGERY_HEADER = 'X-AdoPulse-Request';

/**
 * A failed API call. `fieldErrors` holds per-field messages from a validation problem;
 * `problemType` is the problem's `type`, which tells apart problems with the same status.
 */
export class ApiError extends Error {
  readonly status: number;
  readonly fieldErrors: Readonly<Record<string, readonly string[]>>;
  readonly problemType: string | undefined;

  constructor(
    status: number,
    message: string,
    fieldErrors: Record<string, string[]> = {},
    problemType?: string,
  ) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.fieldErrors = fieldErrors;
    this.problemType = problemType;
  }
}

type Method = 'GET' | 'POST' | 'PUT' | 'DELETE';

type RequestOptions<T> = {
  method?: Method;
  body?: unknown;
  schema?: z.ZodType<T>;
  signal?: AbortSignal;
};

/**
 * Calls the AdoPulse API on the same origin. Sends the antiforgery header on changes, turns
 * ProblemDetails into ApiError, and validates every successful response with its zod schema,
 * so a malformed payload fails loudly here instead of breaking a component.
 */
export async function apiRequest<T = undefined>(path: string, options: RequestOptions<T> = {}): Promise<T> {
  const method = options.method ?? 'GET';
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (method !== 'GET') {
    headers[ANTIFORGERY_HEADER] = '1';
  }
  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  const response = await fetch(new URL(path, window.location.origin), {
    method,
    headers,
    credentials: 'same-origin',
    ...(options.body === undefined ? {} : { body: JSON.stringify(options.body) }),
    ...(options.signal === undefined ? {} : { signal: options.signal }),
  });

  if (!response.ok) {
    throw await toApiError(response);
  }
  if (response.status === 204 || options.schema === undefined) {
    return undefined as T;
  }

  const parsed = options.schema.safeParse(await response.json());
  if (!parsed.success) {
    throw new ApiError(response.status, 'The server sent a response this page does not understand.');
  }
  return parsed.data;
}

async function toApiError(response: Response): Promise<ApiError> {
  const fallback = response.status === 403 ? 'You do not have permission to do this.' : 'The request failed.';
  try {
    const problem = (await response.json()) as {
      type?: unknown;
      title?: unknown;
      detail?: unknown;
      errors?: unknown;
    };
    const message =
      typeof problem.detail === 'string'
        ? problem.detail
        : typeof problem.title === 'string'
          ? problem.title
          : fallback;
    return new ApiError(
      response.status,
      message,
      isFieldErrors(problem.errors) ? problem.errors : {},
      typeof problem.type === 'string' ? problem.type : undefined,
    );
  } catch {
    return new ApiError(response.status, fallback);
  }
}

function isFieldErrors(value: unknown): value is Record<string, string[]> {
  return (
    typeof value === 'object' &&
    value !== null &&
    Object.values(value).every(
      (messages) => Array.isArray(messages) && messages.every((m) => typeof m === 'string'),
    )
  );
}
