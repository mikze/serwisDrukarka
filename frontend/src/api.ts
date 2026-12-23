const SESSION_KEY = 'printshare.session';

export type Session = { token: string; username: string; isAdmin: boolean };

export type Me = {
  username: string;
  isAdmin: boolean;
  maxFiles?: number;
  maxFileSizeMb?: number;
  validUntil?: string | null;
  fileCount: number;
};

export type StoredFile = {
  id: string;
  originalName: string;
  extension: string;
  size: number;
  uploadedAt: string;
  owner: string;
};

export type Rejected = { name: string; reason: string };
export type UploadResult = { added: StoredFile[]; rejected: Rejected[] };

export type Account = {
  username: string;
  maxFiles: number;
  maxFileSizeMb: number;
  validUntil: string | null;
  fileCount: number;
  expired: boolean;
};

export type AccountInput = {
  username?: string;
  password?: string;
  maxFiles: number;
  maxFileSizeMb: number;
  validUntil: string | null;
};

/** Sesja wygasła, konto zablokowane lub usunięte. Aplikacja wylogowuje użytkownika. */
export class SessionError extends Error {}

export function getSession(): Session | null {
  const raw = localStorage.getItem(SESSION_KEY);
  return raw ? (JSON.parse(raw) as Session) : null;
}

export function setSession(session: Session): void {
  localStorage.setItem(SESSION_KEY, JSON.stringify(session));
}

export function clearSession(): void {
  localStorage.removeItem(SESSION_KEY);
}

function jsonInit(method: string, body: unknown): RequestInit {
  return {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  };
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  const session = getSession();
  if (session) headers.set('Authorization', `Bearer ${session.token}`);

  const res = await fetch(path, { ...init, headers });
  const data = await res.json().catch(() => ({}));

  if (res.status === 401 && path !== '/api/login') {
    throw new SessionError(data.error ?? 'Sesja wygasła.');
  }
  if (!res.ok) {
    throw new Error(data.error ?? `Błąd ${res.status}`);
  }
  return data as T;
}

export const api = {
  login: (username: string, password: string) =>
    request<Session>('/api/login', jsonInit('POST', { username, password })),

  me: () => request<Me>('/api/me'),

  listFiles: () => request<StoredFile[]>('/api/files'),

  upload(files: FileList): Promise<UploadResult> {
    const form = new FormData();
    Array.from(files).forEach((f) => form.append('files', f));
    return request<UploadResult>('/api/files', { method: 'POST', body: form });
  },

  deleteFile: (id: string) => request<void>(`/api/files/${id}`, { method: 'DELETE' }),

  print: (id: string, copies: number) =>
    request<{ message: string }>(`/api/files/${id}/print`, jsonInit('POST', { copies })),

  printerStatus: () => request<{ reachable: boolean }>('/api/printer'),

  listAccounts: () => request<Account[]>('/api/accounts'),

  createAccount: (input: AccountInput) =>
    request<Account>('/api/accounts', jsonInit('POST', input)),

  updateAccount: (username: string, input: AccountInput) =>
    request<Account>(`/api/accounts/${encodeURIComponent(username)}`, jsonInit('PUT', input)),

  deleteAccount: (username: string) =>
    request<{ removedFiles: number }>(`/api/accounts/${encodeURIComponent(username)}`, { method: 'DELETE' }),
};
