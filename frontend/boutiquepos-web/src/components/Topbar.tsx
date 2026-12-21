// W1 slice 4a: top bar with menu button (small screens), shop context, user and logout.
// W2 slice 5 (GAP-W1-007): shows a notice when the server refused something on this page (403).
import { useEffect, useState } from 'react';
import { useLocation } from 'react-router-dom';
import { useAuth } from '../auth/useAuth';
import { FORBIDDEN_EVENT } from '../api/apiClient';
import ShopSwitcher from './ShopSwitcher';

interface Props {
  menuOpen: boolean;
  onOpenMenu: () => void;
}

export default function Topbar({ menuOpen, onOpenMenu }: Props) {
  const { user, logout } = useAuth();
  const location = useLocation();
  const [forbidden, setForbidden] = useState(false);

  useEffect(() => {
    const show = () => setForbidden(true);
    window.addEventListener(FORBIDDEN_EVENT, show);
    return () => window.removeEventListener(FORBIDDEN_EVENT, show);
  }, []);

  // A new page starts without the notice.
  useEffect(() => { setForbidden(false); }, [location.pathname]);

  return (
    <>
      <header className="rms-topbar">
        <button
          type="button"
          className="rms-button rms-menu-button"
          aria-expanded={menuOpen}
          onClick={onOpenMenu}
        >
          Menu
        </button>
        <ShopSwitcher />
        <span className="rms-user" title={user?.email}>{user?.email}</span>
        <button type="button" className="rms-button" onClick={logout}>Logout</button>
      </header>
      {forbidden && (
        <div role="alert" data-testid="forbidden-notice"
             style={{ padding: '8px 16px', background: '#fffbeb', borderBottom: '1px solid var(--rs-warning, #d97706)', fontSize: '13px', display: 'flex', justifyContent: 'space-between' }}>
          <span>You do not have permission for part of this page. Ask the owner if you need it.</span>
          <button type="button" className="rms-button" onClick={() => setForbidden(false)}>Close</button>
        </div>
      )}
    </>
  );
}
