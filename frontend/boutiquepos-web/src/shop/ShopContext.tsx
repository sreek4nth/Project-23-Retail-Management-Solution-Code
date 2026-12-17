// W1 slice 4a: the shop the user is working in, shared with every page.
import { createContext, useCallback, useContext, useEffect, useState } from 'react';
import { useAuth } from '../auth/useAuth';
import { getApiError } from '../api/apiError';
import { organizationService } from '../services/organization/organizationService';
import type { MyShop, MyShopScope } from '../types/organization';
import { selectShop } from './selectShop';

interface ShopContextType {
  scope: MyShopScope | null; // null while loading or after an error
  currentShop: MyShop | null;
  error: string;
  chooseShop: (shopId: string) => void;
    reload: () => void;
  billOpen: boolean; // true while a bill is not finished: the shop cannot be changed
  setBillOpen: (open: boolean) => void;
}

const ShopContext = createContext<ShopContextType>({
  scope: null,
  currentShop: null,
  error: '',
  chooseShop: () => {},
    reload: () => {},
  billOpen: false,
  setBillOpen: () => {},
});

export const useShop = () => useContext(ShopContext);

export function ShopProvider({ children }: { children: React.ReactNode }) {
  const { user } = useAuth();
  const storageKey = `currentShop:${user?.userId ?? ''}`; // one saved shop per user
  const [scope, setScope] = useState<MyShopScope | null>(null);
  const [shopId, setShopId] = useState<string | null>(() => localStorage.getItem(storageKey));
  const [error, setError] = useState('');
  const [billOpen, setBillOpen] = useState(false);

  const reload = useCallback(async () => {
    setError('');
    try {
      const { data } = await organizationService.getMyScope();
      // An old backend answers an unknown route with the HTML page, not JSON.
      if (!Array.isArray(data?.shops)) throw new Error('Shops could not be loaded.');
      setScope(data);
    } catch (err) {
      setScope(null);
      setError(getApiError(err, 'Shops could not be loaded.').message);
    }
  }, []);

  useEffect(() => {
    reload();
  }, [reload]);

  const chooseShop = (id: string) => {
    setShopId(id);
    localStorage.setItem(storageKey, id);
  };

  const currentShop = scope ? selectShop(scope.shops, shopId) : null;

  return (
    <ShopContext.Provider value={{ scope, currentShop, error, chooseShop, reload ,billOpen, setBillOpen}}>
      {children}
    </ShopContext.Provider>
  );
}