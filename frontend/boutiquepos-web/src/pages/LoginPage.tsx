import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useAuth } from '../auth/useAuth';
import apiClient from '../api/apiClient';

const LoginPage = () => {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  // W2 slice 5 (GAP-W1-035): after the login ended, the Store ID is kept and a message is shown.
  const [tenantSlug, setTenantSlug] = useState(() => localStorage.getItem('tenantSlug') ?? '');
  const expired = new URLSearchParams(window.location.search).get('expired') === '1';
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  const { login } = useAuth();
  const navigate = useNavigate();

  const handleLogin = async () => {
    setLoading(true);
    setError('');
    try {
      const response = await apiClient.post('/Auth/login', {
        email,
        password,
        tenantSlug,
      });
      login(response.data);
localStorage.setItem('tenantSlug', tenantSlug);
navigate('/dashboard');
    } catch (err: any) {
      setError(err.response?.data?.error || 'Login failed');
    } finally {
      setLoading(false);
    }
  };

  // P5c (productization): the design package's sign-in layout (a dark side with the product name, the form on the
  // right), rebuilt here. Same fields, same call, same Store ID memory and expiry message. The fields are now a form,
  // so Enter signs in, and each label is tied to its box.
  const submit = (e: React.FormEvent) => { e.preventDefault(); if (!loading) void handleLogin(); };
  return (
    <div className="rms-login">
      <aside className="rms-login-side">
        <div className="rms-brand">
          <span className="rms-brand-mark" aria-hidden="true"><i /><i /><i /></span>
          <strong>Retail Management Solution</strong>
        </div>
        <div className="rms-login-pitch">
          <h2>Counter, stock and accounts in one place.</h2>
          <p>Sign in with the store ID and the account that the owner of your shop gave you.</p>
        </div>
        <div className="rms-login-bars" aria-hidden="true"><i /><i /><i /></div>
      </aside>

      <main className="rms-login-main">
        <form className="rms-login-form" onSubmit={submit} noValidate>
          <h1 className="ui-title">Sign in</h1>
          <p className="ui-sub">Use your own account, so every bill carries the right name.</p>

          {expired && !error && (
            <div role="status" data-testid="login-expired" className="ui-note is-warning">
              Your login has ended. Please sign in again.
            </div>
          )}
          {error && <div role="alert" className="ui-note is-danger">{error}</div>}

          <label htmlFor="login-store">Store ID</label>
          <input id="login-store" value={tenantSlug} onChange={e => setTenantSlug(e.target.value)} placeholder="your-store-id" autoComplete="organization" />

          <label htmlFor="login-email">Email</label>
          <input id="login-email" type="email" value={email} onChange={e => setEmail(e.target.value)} placeholder="name@example.com" autoComplete="username" />

          <label htmlFor="login-password">Password</label>
          <input id="login-password" type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password" />

          <button type="submit" className="ui-button is-primary" disabled={loading}>
            {loading ? 'Signing in…' : 'Sign in'}
          </button>
        </form>
      </main>
    </div>
  );
};

export default LoginPage;