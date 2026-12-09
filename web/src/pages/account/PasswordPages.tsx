import { useState } from 'react';
import { useNavigate } from 'react-router';
import { useAuth } from '../../auth/AuthContext';
import { ErrorMessage, Field, PageHeader } from '../../components/Common';

export function LocalSignInForm() {
  const { localSignIn } = useAuth();
  const [userName, setUserName] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      await localSignIn(userName, password);
    } catch (err) {
      setError(err);
      setPassword('');
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="form local-signin" onSubmit={(e) => void submit(e)} aria-label="Sign in with a local account">
      <h2>Local account</h2>
      <Field
        label="User name"
        name="username"
        value={userName}
        onChange={setUserName}
        required
        autoComplete="username"
      />
      <Field
        label="Password"
        name="password"
        type="password"
        value={password}
        onChange={setPassword}
        required
        maxLength={128}
        autoComplete="current-password"
      />
      <ErrorMessage error={error} />
      <button className="primary" type="submit" disabled={busy}>
        Sign in
      </button>
    </form>
  );
}

/** Change password for local accounts. When `forced`, it is the only screen until a temporary password is replaced. */
export function ChangePasswordPage({ forced = false }: { forced?: boolean }) {
  const { changePassword, signOut, me } = useAuth();
  const navigate = useNavigate();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [mismatch, setMismatch] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setMessage(null);
    setMismatch(next !== confirm);
    if (next !== confirm) return;
    try {
      await changePassword(current, next);
      setCurrent('');
      setNext('');
      setConfirm('');
      if (!forced) setMessage('Password changed.');
      else void navigate('/');
    } catch (err) {
      setError(err);
    }
  }

  const body = (
    <form className="card form" onSubmit={(e) => void submit(e)}>
      {forced && (
        <p className="notice" role="status">
          {me?.displayName}, your password was set by an administrator. Choose your own password to continue.
        </p>
      )}
      <Field
        label="Current password"
        name="currentPassword"
        type="password"
        value={current}
        onChange={setCurrent}
        required
        autoComplete="current-password"
      />
      <Field
        label="New password (at least 12 characters)"
        name="newPassword"
        type="password"
        value={next}
        onChange={setNext}
        required
        maxLength={128}
        autoComplete="new-password"
      />
      <Field
        label="Confirm new password"
        name="confirmPassword"
        type="password"
        value={confirm}
        onChange={setConfirm}
        required
        maxLength={128}
        autoComplete="new-password"
      />
      {mismatch && (
        <div className="error" role="alert">
          The new passwords do not match.
        </div>
      )}
      <ErrorMessage error={error} />
      {message && <p role="status">{message}</p>}
      <button className="primary" type="submit">
        Change password
      </button>
      {forced && (
        <button type="button" onClick={() => void signOut()}>
          Sign out
        </button>
      )}
    </form>
  );

  if (forced) {
    return (
      <main className="signin">
        <div className="signin-card">
          <h1>Change your password</h1>
          {body}
        </div>
      </main>
    );
  }

  return (
    <>
      <PageHeader title="Change password" />
      {body}
    </>
  );
}
