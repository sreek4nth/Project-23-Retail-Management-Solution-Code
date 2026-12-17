// W1 slice 4a: top bar with menu button (small screens), shop context, user and logout.
import { useAuth } from '../auth/useAuth';
import ShopSwitcher from './ShopSwitcher';

interface Props {
  menuOpen: boolean;
  onOpenMenu: () => void;
}

export default function Topbar({ menuOpen, onOpenMenu }: Props) {
  const { user, logout } = useAuth();

  return (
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
  );
}