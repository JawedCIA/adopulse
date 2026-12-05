import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { ApiError } from '@/lib/api-client';

import { isSignedOut, retryEveryMs, useRetryWhileSignedOut } from './signed-out';

// F-086 criterion 5: the wall never signs itself out, and comes back by itself.

describe('signed out', () => {
  it('is signed out only when the server refused a request as not signed in', () => {
    expect(isSignedOut([null, new ApiError(401, 'Unauthorized')])).toBe(true);
    expect(
      isSignedOut([new ApiError(403, 'Forbidden'), new ApiError(500, 'Oops'), new Error('network'), null]),
    ).toBe(false);
  });

  describe('retrying', () => {
    beforeEach(() => {
      vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    });
    afterEach(() => {
      vi.useRealTimers();
    });

    function setup(signedOut: boolean) {
      const client = new QueryClient();
      const invalidate = vi.spyOn(client, 'invalidateQueries').mockResolvedValue();
      const wrapper = ({ children }: { children: ReactNode }) => (
        <QueryClientProvider client={client}>{children}</QueryClientProvider>
      );
      const view = renderHook(
        ({ out }: { out: boolean }) => {
          useRetryWhileSignedOut(out);
        },
        { wrapper, initialProps: { out: signedOut } },
      );
      return { invalidate, view };
    }

    it('asks for everything again every minute while signed out, and stops once signed in', () => {
      const { invalidate, view } = setup(true);

      act(() => {
        vi.advanceTimersByTime(retryEveryMs - 1);
      });
      expect(invalidate).not.toHaveBeenCalled();
      act(() => {
        vi.advanceTimersByTime(1);
      });
      expect(invalidate).toHaveBeenCalledTimes(1);
      act(() => {
        vi.advanceTimersByTime(retryEveryMs);
      });
      expect(invalidate).toHaveBeenCalledTimes(2);

      view.rerender({ out: false });
      act(() => {
        vi.advanceTimersByTime(5 * retryEveryMs);
      });
      expect(invalidate).toHaveBeenCalledTimes(2);
    });

    it('does nothing while signed in', () => {
      const { invalidate } = setup(false);

      act(() => {
        vi.advanceTimersByTime(5 * retryEveryMs);
      });
      expect(invalidate).not.toHaveBeenCalled();
    });
  });
});
