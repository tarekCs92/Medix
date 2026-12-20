// Fetch wrapper used by every generated endpoint (orval "mutator").
// Adds the bearer token, parses JSON, and throws ApiError with the server's ProblemDetails.

const TOKEN_KEY = 'medix.accessToken';

let accessToken: string | null = localStorage.getItem(TOKEN_KEY);
const unauthorizedListeners = new Set<() => void>();

export function getAccessToken(): string | null {
  return accessToken;
}

export function setAccessToken(token: string | null): void {
  accessToken = token;
  if (token) {
    localStorage.setItem(TOKEN_KEY, token);
  } else {
    localStorage.removeItem(TOKEN_KEY);
  }
}

/** Called when an authenticated request returns 401 (expired/invalid token). */
export function onUnauthorized(listener: () => void): () => void {
  unauthorizedListeners.add(listener);
  return () => unauthorizedListeners.delete(listener);
}

export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails;

  constructor(status: number, problem: ProblemDetails) {
    super(problem.title ?? `HTTP ${status}`);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
  }

  /** First validation message, or the title. Server titles are user-facing (Arabic). */
  get userMessage(): string {
    const firstError = this.problem.errors && Object.values(this.problem.errors)[0]?.[0];
    return firstError ?? this.problem.title ?? 'حصل خطأ غير متوقع';
  }
}

export async function medixFetch<T>(url: string, options: RequestInit = {}): Promise<T> {
  const headers = new Headers(options.headers);
  headers.set('Accept', 'application/json');
  if (accessToken) {
    headers.set('Authorization', `Bearer ${accessToken}`);
  }

  let response: Response;
  try {
    response = await fetch(url, { ...options, headers });
  } catch {
    throw new ApiError(0, { title: 'مفيش اتصال بالسيرفر' });
  }

  const text = await response.text();
  const body: unknown = text ? JSON.parse(text) : undefined;

  if (!response.ok) {
    if (response.status === 401 && accessToken) {
      unauthorizedListeners.forEach((listener) => listener());
    }
    throw new ApiError(response.status, (body as ProblemDetails | undefined) ?? {});
  }

  return { data: body, status: response.status, headers: response.headers } as T;
}

export default medixFetch;
