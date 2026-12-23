import { useCallback, useEffect, useState } from 'react';
import type { ChangeEvent, FormEvent } from 'react';
import { api, clearSession, getSession, SessionError, setSession } from './api';
import type { Me, Session, StoredFile } from './api';
import AccountsPanel from './AccountsPanel';
import './panels.css';

const ACCEPT = '.pdf,.doc,.docx,.odt,.rtf,.txt,.png,.jpg,.jpeg,.xls,.xlsx,.ods,.ppt,.pptx,.odp';

export type Notice = { type: 'ok' | 'error'; text: string };

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

export default function App() {
  const [session, setCurrent] = useState<Session | null>(() => getSession());
  const logout = useCallback(() => {
    clearSession();
    setCurrent(null);
  }, []);

  if (!session) {
    return (
      <LoginView
        onLogin={(s) => {
          setSession(s);
          setCurrent(s);
        }}
      />
    );
  }
  return <Dashboard session={session} onLogout={logout} />;
}

function LoginView({ onLogin }: { onLogin: (s: Session) => void }) {
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);

  async function submit(e: FormEvent) {
    e.preventDefault();
    setLoading(true);
    setError('');
    try {
      onLogin(await api.login(username.trim(), password));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Błąd logowania');
      setLoading(false);
    }
  }

  return (
    <div className="login">
      <form className="card login-card" onSubmit={submit}>
        <h1>Drukarka sieciowa</h1>
        <label>
          Login
          <input autoFocus autoComplete="username" value={username} onChange={(e) => setUsername(e.target.value)} />
        </label>
        <label>
          Hasło
          <input
            type="password"
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </label>
        {error && <p className="error">{error}</p>}
        <button type="submit" disabled={loading || !username || !password}>
          {loading ? 'Logowanie…' : 'Zaloguj'}
        </button>
      </form>
    </div>
  );
}

function Dashboard({ session, onLogout }: { session: Session; onLogout: () => void }) {
  const isAdmin = session.isAdmin;
  const [tab, setTab] = useState<'files' | 'accounts'>('files');
  const [me, setMe] = useState<Me | null>(null);
  const [files, setFiles] = useState<StoredFile[]>([]);
  const [printerOk, setPrinterOk] = useState<boolean | null>(null);
  const [notice, setNotice] = useState<Notice | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [copies, setCopies] = useState<Record<string, number>>({});

  const handleError = useCallback(
    (err: unknown) => {
      if (err instanceof SessionError) {
        onLogout();
        return;
      }
      setNotice({ type: 'error', text: err instanceof Error ? err.message : 'Nieznany błąd' });
    },
    [onLogout],
  );

  const refresh = useCallback(async () => {
    try {
      const [m, list, printer] = await Promise.all([api.me(), api.listFiles(), api.printerStatus()]);
      setMe(m);
      setFiles(list);
      setPrinterOk(printer.reachable);
    } catch (err) {
      handleError(err);
    }
  }, [handleError]);

  useEffect(() => {
    refresh();
  }, [refresh]);

  const atFileLimit = !isAdmin && !!me && me.fileCount >= (me.maxFiles ?? 0);

  async function onUpload(e: ChangeEvent<HTMLInputElement>) {
    const list = e.target.files;
    if (!list || list.length === 0) return;
    setBusy('upload');
    setNotice(null);
    try {
      const result = await api.upload(list);
      const parts: string[] = [];
      if (result.added.length) parts.push(`Dodano: ${result.added.length}`);
      if (result.rejected.length) {
        parts.push(`Odrzucono: ${result.rejected.map((r) => `${r.name} (${r.reason})`).join('; ')}`);
      }
      setNotice({ type: result.added.length && !result.rejected.length ? 'ok' : 'error', text: parts.join('. ') });
      await refresh();
    } catch (err) {
      handleError(err);
    } finally {
      setBusy(null);
      e.target.value = '';
    }
  }

  async function onPrint(file: StoredFile) {
    const n = copies[file.id] ?? 1;
    setBusy(file.id);
    setNotice(null);
    try {
      const result = await api.print(file.id, n);
      setNotice({ type: 'ok', text: `${file.originalName}: ${result.message}` });
    } catch (err) {
      handleError(err);
    } finally {
      setBusy(null);
    }
  }

  async function onDelete(file: StoredFile) {
    if (!window.confirm(`Usunąć plik ${file.originalName}?`)) return;
    setBusy(file.id);
    try {
      await api.deleteFile(file.id);
      await refresh();
    } catch (err) {
      handleError(err);
    } finally {
      setBusy(null);
    }
  }

  const printerLabel =
    printerOk === null ? 'Sprawdzanie…' : printerOk ? 'Drukarka dostępna' : 'Drukarka niedostępna';

  return (
    <div className="page">
      <header className="topbar">
        <div>
          <h1>Drukarka sieciowa</h1>
          <span className="muted">
            zalogowany: {session.username}
            {isAdmin ? ' (administrator)' : ''}
          </span>
        </div>
        <div className="topbar-actions">
          <span className={`status ${printerOk ? 'on' : printerOk === false ? 'off' : ''}`}>{printerLabel}</span>
          <button className="secondary" onClick={refresh}>Odśwież</button>
          <button className="secondary" onClick={onLogout}>Wyloguj</button>
        </div>
      </header>

      {isAdmin && (
        <nav className="tabs">
          <button className={tab === 'files' ? '' : 'secondary'} onClick={() => setTab('files')}>Pliki</button>
          <button className={tab === 'accounts' ? '' : 'secondary'} onClick={() => setTab('accounts')}>Konta</button>
        </nav>
      )}

      {notice && <div className={`notice ${notice.type}`}>{notice.text}</div>}

      {isAdmin && tab === 'accounts' ? (
        <AccountsPanel onChanged={refresh} onError={handleError} onNotice={setNotice} />
      ) : (
        <>
          <section className="card">
            <h2>Limity konta</h2>
            {isAdmin ? (
              <p className="hint">Administrator: bez limitu liczby plików. Limit serwera: 50 MB na plik.</p>
            ) : (
              <p className="hint">
                Pliki: {me?.fileCount ?? 0} / {me?.maxFiles ?? '…'} · max {me?.maxFileSizeMb ?? '…'} MB na plik ·
                ważne do: {me?.validUntil ?? 'bez limitu'}
              </p>
            )}
          </section>

          <section className="card">
            <h2>Prześlij plik</h2>
            <p className="hint">PDF, Word, Excel, PowerPoint, OpenDocument, RTF, TXT, PNG, JPG.</p>
            {atFileLimit ? (
              <p className="error">Osiągnięto limit liczby plików. Usuń któryś, żeby dodać nowy.</p>
            ) : (
              <label className={`upload ${busy === 'upload' ? 'disabled' : ''}`}>
                <input type="file" multiple accept={ACCEPT} onChange={onUpload} disabled={busy === 'upload'} />
                {busy === 'upload' ? 'Przesyłanie…' : 'Wybierz pliki'}
              </label>
            )}
          </section>

          <section className="card">
            <h2>Pliki</h2>
            {files.length === 0 ? (
              <p className="hint">Brak plików. Prześlij coś powyżej.</p>
            ) : (
              <table>
                <thead>
                  <tr>
                    <th>Nazwa</th>
                    <th>Typ</th>
                    <th>Rozmiar</th>
                    <th>Dodano</th>
                    {isAdmin && <th>Właściciel</th>}
                    <th>Kopie</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {files.map((f) => (
                    <tr key={f.id}>
                      <td className="name">{f.originalName}</td>
                      <td>{f.extension.replace('.', '').toUpperCase()}</td>
                      <td>{formatSize(f.size)}</td>
                      <td>{new Date(f.uploadedAt).toLocaleString('pl-PL')}</td>
                      {isAdmin && <td>{f.owner}</td>}
                      <td>
                        <input
                          className="copies"
                          type="number"
                          min={1}
                          max={10}
                          value={copies[f.id] ?? 1}
                          onChange={(e) =>
                            setCopies({ ...copies, [f.id]: Math.min(10, Math.max(1, Number(e.target.value) || 1)) })
                          }
                        />
                      </td>
                      <td className="actions">
                        <button onClick={() => onPrint(f)} disabled={busy !== null || printerOk === false}>
                          {busy === f.id ? 'Drukowanie…' : 'Drukuj'}
                        </button>
                        <button className="danger" onClick={() => onDelete(f)} disabled={busy !== null}>
                          Usuń
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </section>
        </>
      )}
    </div>
  );
}
