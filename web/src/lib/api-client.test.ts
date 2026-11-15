import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { z } from 'zod';

import { server } from '@/test/msw';

import { ANTIFORGERY_HEADER, ApiError, apiRequest } from './api-client';

describe('apiRequest', () => {
  it('sends the antiforgery header on changes but not on reads', async () => {
    const seen: Record<string, string | null> = {};
    server.use(
      http.get('*/api/probe', ({ request }) => {
        seen.get = request.headers.get(ANTIFORGERY_HEADER);
        return HttpResponse.json({});
      }),
      http.post('*/api/probe', ({ request }) => {
        seen.post = request.headers.get(ANTIFORGERY_HEADER);
        return new HttpResponse(null, { status: 204 });
      }),
    );

    await apiRequest('/api/probe');
    await apiRequest('/api/probe', { method: 'POST', body: { a: 1 } });

    expect(seen).toEqual({ get: null, post: '1' });
  });

  it('turns a validation problem into field errors', async () => {
    server.use(
      http.post('*/api/probe', () =>
        HttpResponse.json(
          {
            title: 'One or more validation errors occurred.',
            status: 400,
            errors: { name: ['Enter a name.'] },
          },
          { status: 400 },
        ),
      ),
    );

    const error = await apiRequest('/api/probe', { method: 'POST', body: {} }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(400);
    expect((error as ApiError).fieldErrors).toEqual({ name: ['Enter a name.'] });
  });

  it('keeps the problem type so callers can tell problems apart', async () => {
    server.use(
      http.get('*/api/probe', () =>
        HttpResponse.json(
          { type: 'urn:adopulse:problem:sign-in-required', title: 'Sign in required', status: 401 },
          { status: 401 },
        ),
      ),
    );

    const error = await apiRequest('/api/probe').catch((e: unknown) => e);

    expect((error as ApiError).status).toBe(401);
    expect((error as ApiError).problemType).toBe('urn:adopulse:problem:sign-in-required');
  });

  it('rejects a response that does not match its schema', async () => {
    server.use(http.get('*/api/probe', () => HttpResponse.json({ name: 42 })));

    await expect(apiRequest('/api/probe', { schema: z.object({ name: z.string() }) })).rejects.toThrow(
      'does not understand',
    );
  });

  it('handles a server error without a problem body', async () => {
    server.use(http.get('*/api/probe', () => new HttpResponse('oops', { status: 500 })));

    const error = await apiRequest('/api/probe').catch((e: unknown) => e);

    expect((error as ApiError).status).toBe(500);
  });
});
