import { ApiError, request, resetAntiforgeryToken } from './client';

function jsonResponse(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } });
}

describe('api client', () => {
  beforeEach(() => resetAntiforgeryToken());

  it('sends the anti-forgery header on unsafe requests only', async () => {
    const calls: { url: string; init?: RequestInit }[] = [];
    const fake = (async (url: string, init?: RequestInit) => {
      calls.push({ url, init });
      if (url === '/api/auth/antiforgery') return jsonResponse(200, { token: 'tok-1' });
      return jsonResponse(200, { ok: true });
    }) as typeof fetch;

    await request('GET', '/api/customers', undefined, fake);
    expect((calls[0]!.init!.headers as Record<string, string>)['X-XSRF-TOKEN']).toBeUndefined();

    await request('POST', '/api/customers', { name: 'x' }, fake);
    expect(calls[1]!.url).toBe('/api/auth/antiforgery');
    expect((calls[2]!.init!.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('tok-1');
    expect(calls[2]!.init!.credentials).toBe('same-origin');
  });

  it('turns problem details into user-facing errors without internals', async () => {
    const fake = (async () =>
      jsonResponse(400, {
        title: 'Validation failed.',
        errors: { name: ['Required.'] },
        correlationId: 'abc123',
      })) as unknown as typeof fetch;
    const error = await request('GET', '/api/x', undefined, fake).catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).describe()).toBe('name: Required. (ref abc123)');
  });

  it('includes the server explanation of a conflict', async () => {
    const fake = (async () =>
      jsonResponse(409, {
        title: 'Conflict.',
        detail: 'No Utelogy API key is configured for this instance.',
        correlationId: 'c1',
      })) as unknown as typeof fetch;
    const error = (await request('GET', '/api/x', undefined, fake).catch((e: unknown) => e)) as ApiError;
    expect(error.describe()).toBe('Conflict. No Utelogy API key is configured for this instance. (ref c1)');
  });

  it('describes forbidden and not-found responses generically', () => {
    expect(new ApiError(403, 'Forbidden.').describe()).toBe('You do not have permission to do that.');
    expect(new ApiError(404, 'Not found.').describe()).toMatch(/outside your assigned customers/);
  });
});
