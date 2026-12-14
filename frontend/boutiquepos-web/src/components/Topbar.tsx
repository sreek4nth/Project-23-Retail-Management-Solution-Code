// Phase 10 UI/UX — updated to use BoutiquePOS design tokens (--rs-*)
// instead of hardcoded colors. Same layout, same behavior — the "Owner
// Dashboard" label, user email, and Logout button all work exactly as before.

import { useAuth } from '../auth/useAuth';

const Topbar = () => {
  const { user, logout } = useAuth();

  return (
    <div
      style={{
        height: '60px',
        background: 'var(--rs-white)',
        borderBottom: '1px solid var(--rs-neutral-300)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'space-between',
        padding: '0 24px',
      }}
    >
      <div style={{ fontWeight: 'bold', color: 'var(--rs-neutral-900)' }}>Owner Dashboard</div>
      <div style={{ display: 'flex', alignItems: 'center', gap: '16px' }}>
        <span style={{ color: 'var(--rs-neutral-600)' }}>{user?.email}</span>
        <button
          onClick={logout}
          style={{
            background: 'var(--rs-danger)',
            color: 'var(--rs-white)',
            border: 'none',
            padding: '6px 16px',
            borderRadius: 'var(--rs-radius)',
            cursor: 'pointer',
          }}
        >
          Logout
        </button>
      </div>
    </div>
  );
};

export default Topbar;