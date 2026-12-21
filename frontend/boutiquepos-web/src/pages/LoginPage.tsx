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

  return (
    <div style={{
      minHeight: '100vh',
            background: 'var(--rs-primary)',
      display: 'flex',
      alignItems: 'center',
      justifyContent: 'center'
    }}>
      <div style={{
        background: 'white',
        padding: '40px',
        borderRadius: '12px',
                width: 'min(380px, 92vw)',
        boxSizing: 'border-box',
        boxShadow: '0 10px 40px rgba(0,0,0,0.3)'
      }}>
                <h1 style={{ fontSize: '24px', margin: '0 0 8px' }}>Retail Management Solution</h1>
        <p style={{ color: '#666', marginBottom: '24px' }}>Sign in to your account</p>

        {expired && !error && (
          <div role="status" data-testid="login-expired" style={{ background: '#fffbeb', color: '#92400e', padding: '10px', borderRadius: '6px', marginBottom: '16px' }}>
            Your login has ended. Please sign in again.
          </div>
        )}

        {error && (
          <div style={{ background: '#fee', color: '#e94560', padding: '10px', borderRadius: '6px', marginBottom: '16px' }}>
            {error}
          </div>
        )}

        <div style={{ marginBottom: '16px' }}>
          <label style={{ display: 'block', marginBottom: '6px', color: '#333' }}>Store ID</label>
          <input
            value={tenantSlug}
            onChange={e => setTenantSlug(e.target.value)}
            placeholder="abc-boutique"
            style={{ width: '100%', padding: '10px', border: '1px solid #ddd', borderRadius: '6px', boxSizing: 'border-box' }}
          />
        </div>

        <div style={{ marginBottom: '16px' }}>
          <label style={{ display: 'block', marginBottom: '6px', color: '#333' }}>Email</label>
          <input
            value={email}
            onChange={e => setEmail(e.target.value)}
            placeholder="owner@boutique.com"
            style={{ width: '100%', padding: '10px', border: '1px solid #ddd', borderRadius: '6px', boxSizing: 'border-box' }}
          />
        </div>

        <div style={{ marginBottom: '24px' }}>
          <label style={{ display: 'block', marginBottom: '6px', color: '#333' }}>Password</label>
          <input
            type="password"
            value={password}
            onChange={e => setPassword(e.target.value)}
            placeholder="••••••••"
            style={{ width: '100%', padding: '10px', border: '1px solid #ddd', borderRadius: '6px', boxSizing: 'border-box' }}
          />
        </div>

        <button
          onClick={handleLogin}
          disabled={loading}
          style={{
            width: '100%',
            padding: '12px',
                        background: 'var(--rs-primary)',
            color: 'white',
            border: 'none',
            borderRadius: '6px',
            fontSize: '16px',
            cursor: loading ? 'not-allowed' : 'pointer'
          }}>
          {loading ? 'Signing in...' : 'Sign In'}
        </button>
      </div>
    </div>
  );
};

export default LoginPage;