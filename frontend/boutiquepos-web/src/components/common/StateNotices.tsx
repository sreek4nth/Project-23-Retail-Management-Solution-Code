// W4 slice 8 (UX-05; Set 02 contract 07): shared notices for the W4 workspaces.
//   - UncertainNotice: the answer was lost. Says so in words, gives the operation ID and a "Check status" link,
//     and never claims success. Pressing the action again sends the same ID, so it cannot post twice.
//   - DeniedNotice: the server refused access; offers a safe way back.
//   - LoadingNotice: truthful progress; old data for another shop or day is not shown meanwhile.
import { Link } from 'react-router-dom';

export function UncertainNotice({ operationKey, onCheck }: { operationKey: string; onCheck?: () => void }) {
  return (
    <div role="alert" data-testid="uncertain-notice"
      style={{ border: '1px solid var(--rs-warning)', background: 'var(--rs-warning-bg)', borderRadius: 'var(--rs-radius)', padding: '10px 12px', fontSize: '13px', margin: '8px 0' }}>
      <strong>Result not confirmed.</strong> The server did not answer, so it is not known whether this was saved.
      Check the status before doing anything else. Sending it again is safe: it uses the same operation ID.
      <br />Operation ID: <code>{operationKey}</code>{' '}
      <Link to={`/operations?key=${encodeURIComponent(operationKey)}`}>Check status</Link>
      {onCheck && <> {' · '}<button type="button" onClick={onCheck}>Reload this list</button></>}
    </div>
  );
}

export function DeniedNotice({ message }: { message?: string }) {
  return (
    <div role="alert" data-testid="denied-notice"
      style={{ border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '10px 12px', fontSize: '13px', margin: '8px 0' }}>
      <strong>No access.</strong> {message ?? 'You do not have permission for this page or this shop.'}{' '}
      <Link to="/">Back to the dashboard</Link>
    </div>
  );
}

export function LoadingNotice({ what }: { what: string }) {
  return <p role="status" data-testid="loading-notice" style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>Loading {what}…</p>;
}

/** Wide tables scroll inside this box on narrow screens instead of being cut off. */
export function ScrollBox({ children }: { children: React.ReactNode }) {
  return <div style={{ overflowX: 'auto', maxWidth: '100%' }}>{children}</div>;
}
