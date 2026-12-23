import { useCallback, useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { api, SessionError } from './api';
import type { Account, AccountInput } from './api';
import type { Notice } from './App';

type Form = {
  username: string;
  password: string;
  maxFiles: string;
  maxFileSizeMb: string;
  validUntil: string;
};

const emptyForm = (): Form => ({
  username: '',
  password: '',
  maxFiles: '10',
  maxFileSizeMb: '20',
  validUntil: '',
});

type Props = {
  onChanged: () => void;
  onError: (err: unknown) => void;
  onNotice: (n: Notice) => void;
};

export default function AccountsPanel({ onChanged, onError, onNotice }: Props) {
  const [accounts, setAccounts] = useState<Account[]>([]);
  const [editing, setEditing] = useState<Account | null>(null);
  const [form, setForm] = useState<Form>(emptyForm());
  const [formError, setFormError] = useState('');
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    try {
      setAccounts(await api.listAccounts());
    } catch (err) {
      onError(err);
    }
  }, [onError]);

  useEffect(() => {
    load();
  }, [load]);

  function startNew() {
    setEditing(null);
    setForm(emptyForm());
    setFormError('');
  }

  function startEdit(a: Account) {
    setEditing(a);
    setForm({
      username: a.username,
      password: '',
      maxFiles: String(a.maxFiles),
      maxFileSizeMb: String(a.maxFileSizeMb),
      validUntil: a.validUntil ?? '',
    });
    setFormError('');
  }

  async function save(e: FormEvent) {
    e.preventDefault();
    setSaving(true);
    setFormError('');
    const input: AccountInput = {
      username: form.username.trim(),
      password: form.password || undefined,
      maxFiles: Number(form.maxFiles),
      maxFileSizeMb: Number(form.maxFileSizeMb),
      validUntil: form.validUntil || null,
    };
    try {
      if (editing) {
        await api.updateAccount(editing.username, input);
        onNotice({ type: 'ok', text: `Zapisano zmiany konta ${editing.username}.` });
      } else {
        await api.createAccount(input);
        onNotice({ type: 'ok', text: `Utworzono konto ${input.username}.` });
      }
      startNew();
      await load();
      onChanged();
    } catch (err) {
      if (err instanceof SessionError) onError(err);
      else setFormError(err instanceof Error ? err.message : 'Błąd zapisu');
    } finally {
      setSaving(false);
    }
  }

  async function remove(a: Account) {
    if (!window.confirm(`Usunąć konto ${a.username} razem z jego plikami (${a.fileCount})?`)) return;
    try {
      const result = await api.deleteAccount(a.username);
      onNotice({ type: 'ok', text: `Usunięto konto ${a.username} (usunięto plików: ${result.removedFiles}).` });
      if (editing?.username === a.username) startNew();
      await load();
      onChanged();
    } catch (err) {
      onError(err);
    }
  }

  return (
    <>
      <section className="card">
        <h2>{editing ? `Edycja konta: ${editing.username}` : 'Nowe konto'}</h2>
        <form className="form-grid" onSubmit={save}>
          <label>
            Login
            <input
              value={form.username}
              disabled={!!editing}
              required
              onChange={(e) => setForm({ ...form, username: e.target.value })}
            />
          </label>
          <label>
            {editing ? 'Nowe hasło (puste = bez zmian)' : 'Hasło'}
            <input
              type="password"
              value={form.password}
              required={!editing}
              onChange={(e) => setForm({ ...form, password: e.target.value })}
            />
          </label>
          <label>
            Maks. liczba plików
            <input
              type="number"
              min={1}
              max={1000}
              value={form.maxFiles}
              required
              onChange={(e) => setForm({ ...form, maxFiles: e.target.value })}
            />
          </label>
          <label>
            Maks. rozmiar pliku (MB)
            <input
              type="number"
              min={1}
              max={50}
              value={form.maxFileSizeMb}
              required
              onChange={(e) => setForm({ ...form, maxFileSizeMb: e.target.value })}
            />
          </label>
          <label>
            Ważne do (włącznie)
            <input
              type="date"
              value={form.validUntil}
              onChange={(e) => setForm({ ...form, validUntil: e.target.value })}
            />
            <span className="hint">puste = bez limitu czasu</span>
          </label>
          <div className="form-actions">
            {formError && <p className="error">{formError}</p>}
            <button type="submit" disabled={saving}>
              {editing ? 'Zapisz zmiany' : 'Utwórz konto'}
            </button>
            {editing && (
              <button type="button" className="secondary" onClick={startNew}>
                Anuluj
              </button>
            )}
          </div>
        </form>
      </section>

      <section className="card">
        <h2>Konta ({accounts.length})</h2>
        {accounts.length === 0 ? (
          <p className="hint">Brak kont. Utwórz pierwsze powyżej.</p>
        ) : (
          <table>
            <thead>
              <tr>
                <th>Login</th>
                <th>Pliki</th>
                <th>Max plików</th>
                <th>Max MB / plik</th>
                <th>Ważne do</th>
                <th>Status</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {accounts.map((a) => (
                <tr key={a.username}>
                  <td className="name">{a.username}</td>
                  <td>{a.fileCount}</td>
                  <td>{a.maxFiles}</td>
                  <td>{a.maxFileSizeMb}</td>
                  <td>{a.validUntil ?? 'bez limitu'}</td>
                  <td>
                    <span className={`badge ${a.expired ? 'off' : 'on'}`}>{a.expired ? 'wygasło' : 'aktywne'}</span>
                  </td>
                  <td className="actions">
                    <button className="secondary" onClick={() => startEdit(a)}>Edytuj</button>
                    <button className="danger" onClick={() => remove(a)}>Usuń</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </>
  );
}
