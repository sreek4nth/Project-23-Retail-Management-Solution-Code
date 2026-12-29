// W1 slice 4a: top bar with menu button (small screens), shop context, user and logout.
// W2 slice 5 (GAP-W1-007): shows a notice when the server refused something on this page (403).
// P1 (productization, look from Aliya's design package): the business day and the name and role of the person,
// so it is always clear where and as whom one works.
import { useEffect, useState } from 'react';
import { useLocation } from 'react-router-dom';
import { useAuth } from '../auth/useAuth';
import { FORBIDDEN_EVENT } from '../api/apiClient';
import { showDate } from '../services/format/dates';
import { roleLabel } from '../services/roleLabel';
import ShopSwitcher from './ShopSwitcher';
import Icon from './ui/Icon';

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
          <Icon name="menu" /> Menu
        </button>
        <ShopSwitcher />
        <span className="rms-day" title="Today, India time">{showDate(new Date())}</span>
        <span className="rms-user" title={user?.email}>
          <Icon name="user" />
          <span>{user?.fullName || user?.email}<small>{user?.role ? roleLabel(user.role) : ''}</small></span>
        </span>
        <button type="button" className="rms-button" onClick={logout}><Icon name="exit" size={16} /> Logout</button>
      </header>
      {forbidden && (
        <div role="alert" data-testid="forbidden-notice" className="ui-note is-warning rms-forbidden">
          <span>You do not have permission for part of this page. Ask the owner if you need it.</span>
          <button type="button" className="rms-button" onClick={() => setForbidden(false)}>Close</button>
        </div>
      )}
    </>
  );
}
