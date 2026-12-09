// Same-origin JSON client. Cookies carry the session; unsafe requests carry the anti-forgery token header.

export class ApiError extends Error {
  readonly status: number;
  readonly errors: Record<string, string[]>;
  readonly correlationId: string | null;
  readonly detail: string | null;

  constructor(
    status: number,
    title: string,
    errors: Record<string, string[]> = {},
    correlationId: string | null = null,
    detail: string | null = null,
  ) {
    super(title);
    this.status = status;
    this.errors = errors;
    this.correlationId = correlationId;
    this.detail = detail;
  }

  /** A user-facing message; never includes server internals. */
  describe(): string {
    if (this.status === 403) return 'You do not have permission to do that.';
    if (this.status === 404) return 'Not found, or outside your assigned customers.';
    const fieldErrors = Object.entries(this.errors).map(([field, messages]) => `${field}: ${messages.join(' ')}`);
    const base =
      fieldErrors.length > 0 ? fieldErrors.join(' · ') : this.detail ? `${this.message} ${this.detail}` : this.message;
    return this.correlationId ? `${base} (ref ${this.correlationId})` : base;
  }
}

let antiforgeryToken: string | null = null;

export async function refreshAntiforgeryToken(fetchImpl: typeof fetch = fetch): Promise<string> {
  const response = await fetchImpl('/api/auth/antiforgery', { credentials: 'same-origin' });
  const body = (await response.json()) as { token: string };
  antiforgeryToken = body.token;
  return body.token;
}

export function resetAntiforgeryToken(): void {
  antiforgeryToken = null;
}

const unsafeMethods = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

export async function request<T>(
  method: string,
  url: string,
  body?: unknown,
  fetchImpl: typeof fetch = fetch,
): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (unsafeMethods.has(method)) {
    headers['X-XSRF-TOKEN'] = antiforgeryToken ?? (await refreshAntiforgeryToken(fetchImpl));
  }

  const response = await fetchImpl(url, {
    method,
    headers,
    credentials: 'same-origin',
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  if (!response.ok) {
    let problem: { title?: string; detail?: string; errors?: Record<string, string[]>; correlationId?: string } = {};
    try {
      problem = await response.json();
    } catch {
      // Non-JSON error body.
    }
    throw new ApiError(
      response.status,
      problem.title ?? `Request failed (${response.status})`,
      problem.errors ?? {},
      problem.correlationId ?? response.headers.get('X-Correlation-ID'),
      problem.detail ?? null,
    );
  }

  if (response.status === 204) return undefined as T;
  const contentType = response.headers.get('Content-Type') ?? '';
  return (contentType.includes('json') ? await response.json() : await response.text()) as T;
}

export const api = {
  get: <T>(url: string) => request<T>('GET', url),
  post: <T>(url: string, body?: unknown) => request<T>('POST', url, body ?? {}),
  put: <T>(url: string, body: unknown) => request<T>('PUT', url, body),
  del: <T = void>(url: string) => request<T>('DELETE', url),
};
