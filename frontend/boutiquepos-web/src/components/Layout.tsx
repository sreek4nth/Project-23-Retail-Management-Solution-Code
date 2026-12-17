// W1 slice 4a: application shell. Wide screens: fixed menu. Small screens: menu opens over the page.
import { useEffect, useState } from 'react';
import { Outlet, useLocation } from 'react-router-dom';
import { ShopProvider } from '../shop/ShopContext';
import Sidebar from './Sidebar';
import Topbar from './Topbar';

export default function Layout() {
  const [menuOpen, setMenuOpen] = useState(false);
  const { pathname } = useLocation();

  // Close the menu after the user opens a page.
  useEffect(() => setMenuOpen(false), [pathname]);

  // Close the menu with the Esc key.
  useEffect(() => {
    if (!menuOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setMenuOpen(false);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [menuOpen]);

  return (
    <ShopProvider>
      <div className="rms-shell">
        <div className={menuOpen ? 'rms-menu is-open' : 'rms-menu'}>
          <Sidebar />
        </div>
        {menuOpen && (
          <button
            type="button"
            className="rms-backdrop"
            aria-label="Close menu"
            onClick={() => setMenuOpen(false)}
          />
        )}
        <div className="rms-main">
          <Topbar menuOpen={menuOpen} onOpenMenu={() => setMenuOpen(true)} />
          <main className="rms-content">
            <Outlet />
          </main>
        </div>
      </div>
    </ShopProvider>
  );
}