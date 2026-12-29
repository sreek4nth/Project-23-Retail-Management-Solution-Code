// P1 (productization): the main menu in eight groups (idea and look from Aliya's design package, rebuilt here).
// The group of the open page is open; the others show only their name. Lines and roles: navigation.ts.
import { useEffect, useMemo, useState } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { useAuth } from '../auth/useAuth';
import Icon from './ui/Icon';
import { groupOf, navigationFor, type NavItem } from './navigation';

export default function Sidebar() {
  const { user } = useAuth();
  const { pathname } = useLocation();
  const groups = useMemo(() => navigationFor(user?.role), [user?.role]);
  const current = groupOf(pathname, groups);
  const [open, setOpen] = useState<string | null>(current);

  // A page of another group opens that group.
  useEffect(() => { setOpen(current); }, [current]);

  const line = (item: NavItem) => (
    <NavLink key={item.to} className="rms-nav-link" to={item.to} end={item.end}>{item.label}</NavLink>
  );

  return (
    <div className="rms-side">
      <div className="rms-brand">
        <span className="rms-brand-mark" aria-hidden="true"><i /><i /><i /></span>
        <span>Retail Management<small>Solution</small></span>
      </div>
      <nav aria-label="Main menu" className="rms-nav">
        {groups.map((g) => g.to ? (
          <NavLink key={g.id} className="rms-nav-group" to={g.to}><Icon name={g.icon} /> <span>{g.label}</span></NavLink>
        ) : (
          <div key={g.id} className={g.id === current ? 'rms-nav-block is-current' : 'rms-nav-block'}>
            <button type="button" className="rms-nav-group" aria-expanded={open === g.id} onClick={() => setOpen(open === g.id ? null : g.id)}>
              <Icon name={g.icon} /> <span>{g.label}</span> <Icon name="chevron" size={14} />
            </button>
            <div className="rms-nav-items" hidden={open !== g.id}>
              {g.sections.map((s, i) => (
                <div key={s.title ?? i}>
                  {s.title && <p className="rms-nav-title">{s.title}</p>}
                  {s.items.map(line)}
                </div>
              ))}
            </div>
          </div>
        ))}
      </nav>
    </div>
  );
}
