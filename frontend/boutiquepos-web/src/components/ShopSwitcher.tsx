// W1 slice 4a: always shows the current legal entity and shop.
import Icon from './ui/Icon';
import { useShop } from '../shop/ShopContext';

export default function ShopSwitcher() {
  const { scope, currentShop, error, chooseShop, reload,billOpen } = useShop();

  if (error) {
    return (
      <div className="rms-shop" role="alert">
        {error}{' '}
        <button type="button" className="rms-button" onClick={reload}>Try again</button>
      </div>
    );
  }

  if (!scope) return <div className="rms-shop">Loading shops…</div>;

  if (scope.shops.length === 0) {
    return (
      <div className="rms-shop">
        {scope.allShops ? 'No shop created yet.' : 'No shop assigned to you. Ask the owner for access.'}
      </div>
    );
  }

  return (
    <div className="rms-shop">
      <Icon name="shop" />
      <span className="rms-muted">{currentShop ? currentShop.legalEntityName : 'Choose your shop'}</span>
      {scope.shops.length === 1 ? (
        <strong>{scope.shops[0].code} – {scope.shops[0].name}</strong>
      ) : (
        <select
          aria-label="Current shop"
          value={currentShop?.shopId ?? ''}
           disabled={billOpen}
          onChange={(e) => chooseShop(e.target.value)}
        >
          <option value="" disabled>Select a shop</option>
          {scope.shops.map((s) => (
            <option key={s.shopId} value={s.shopId}>{s.code} – {s.name}</option>
          ))}
        </select>
      )}
      {/* GAP-W1-021: remove this line when transactions are linked to shops. */}
      {scope.shops.length > 1 && (
        <div className="rms-muted rms-shop-note">
          {billOpen ? 'Finish, hold or clear the bill to change shop.' : 'Sales and stock still cover all shops.'}
        </div>
      )}
    </div>
  );
}