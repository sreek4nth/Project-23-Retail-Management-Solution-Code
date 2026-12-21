import { useState, useEffect, useCallback, useRef } from 'react';
import { useNavigate } from 'react-router-dom';
import { ProductForm } from '../../components/catalog/ProductForm';
import Pager from '../../components/common/Pager';
import { productService } from '../../services/catalog/productService';
import { categoryService } from '../../services/catalog/categoryService';
import { brandService } from '../../services/catalog/brandService';
import { settingsService } from '../../services/settings/settingsService';
import type { Product, ProductFormData, Category, Brand } from '../../types/catalog';

type Modal = { mode: 'create' } | { mode: 'edit'; product: Product } | null;

export default function ProductsPage() {
  const navigate = useNavigate();
  const [products, setProducts] = useState<Product[]>([]);
  const [categories, setCategories] = useState<Category[]>([]);
  const [brands, setBrands] = useState<Brand[]>([]);
    const [brandRequired, setBrandRequired] = useState(false);
  const [loading, setLoading] = useState(true);
  const [modal, setModal] = useState<Modal>(null);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState('');
  const [pageError, setPageError] = useState('');
  const [filterCategory, setFilterCategory] = useState('');
  const [filterBrand, setFilterBrand] = useState('');
  // W1 slice 5b-1: search and pages. searchText = what is typed; search = sent 300 ms after typing stops.
  const [searchText, setSearchText] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const lastRequest = useRef(0);
  
  const loadMeta = useCallback(async () => {
    const [catRes, brandRes] = await Promise.all([
      categoryService.getAll(true),
      brandService.getAll(true),
    ]);
    setCategories(catRes.data);
    setBrands(brandRes.data);
  }, []);

    const load = useCallback(async () => {
    const request = ++lastRequest.current; // ignore a slow answer to an older search
    setLoading(true);
    setPageError('');
    try {
      const { data } = await productService.getPage({
        search: search || undefined,
        categoryId: filterCategory || undefined,
        brandId: filterBrand || undefined,
        page,
      });
      if (request !== lastRequest.current) return;
      setProducts(data.items);
      setTotalPages(data.totalPages);
      setTotalCount(data.totalCount);
      setPage(data.page);
    } catch {
      if (request === lastRequest.current) setPageError('Failed to load products. Please try again.');
    } finally {
      if (request === lastRequest.current) setLoading(false);
    }
  }, [search, filterCategory, filterBrand, page]);

  // W2 slice 1: go back to page 1 only when the search text really changed. Before, the timer also
  // fired once when the page opened and could undo a quick "Next" click (seen as a flaky test).
  const appliedSearch = useRef('');
  useEffect(() => {
    const timer = setTimeout(() => {
      const trimmed = searchText.trim();
      if (trimmed === appliedSearch.current) return;
      appliedSearch.current = trimmed;
      setSearch(trimmed);
      setPage(1);
    }, 300);
    return () => clearTimeout(timer);
  }, [searchText]);

  useEffect(() => { loadMeta(); }, [loadMeta]);
  
  // W1 slice 5c: company setting "Brand is required for products". The server checks it too.
  useEffect(() => {
    settingsService.getEffective({ id: 'company', label: 'Company', level: 'Group', scopeId: '' })
      .then(({ data }) => setBrandRequired(data.find((s) => s.key === 'catalog.brand_required')?.value === 'true'))
      .catch(() => setBrandRequired(false)); // if it cannot be read, the server still refuses on save
  }, []);
  useEffect(() => { load(); }, [load]);

  // W1 slice 5d: a category or brand added inside the product form joins the lists at once.
  const byName = (a: { name: string }, b: { name: string }) => a.name.localeCompare(b.name);
  const createCategory = async (name: string) => {
    const { data } = await categoryService.create({ name });
    setCategories((prev) => [...prev, data].sort(byName));
    return data;
  };
  const createBrand = async (name: string) => {
    const { data } = await brandService.create({ name });
    setBrands((prev) => [...prev, data].sort(byName));
    return data;
  };

  const handleSubmit = async (data: ProductFormData) => {
    setSubmitting(true);
    setFormError('');
    try {
      if (modal?.mode === 'edit') {
        await productService.update(modal.product.id, data);
      } else {
        await productService.create(data);
      }
      setModal(null);
      await load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'An error occurred. Please try again.');
    } finally {
      setSubmitting(false);
    }
  };

  const handleDeactivate = async (id: string, name: string) => {
    if (!confirm(`Deactivate product "${name}"?`)) return;
    try {
      await productService.deactivate(id);
      await load();
    } catch (err: any) {
      alert(err?.response?.data?.error ?? 'Failed to deactivate product.');
    }
  };

  const variantLabel = (count: number) =>
    count === 1 ? '1 variant' : `${count} variants`;

  return (
    <div style={{ padding: '24px', maxWidth: '1100px', margin: '0 auto' }}>

      {/* Page Header */}
      <div style={{
        background: 'var(--rs-white)',
        borderRadius: 'var(--rs-radius)',
        padding: '20px 24px',
        marginBottom: '20px',
        border: '1px solid var(--rs-neutral-300)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'space-between'
      }}>
        <div style={{ textAlign: 'left' }}>
          <h1 style={{ fontSize: '20px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>
            Products
          </h1>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
            Manage your product catalog
          </p>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
          {/* Filters */}
          <select
            value={filterCategory}
            onChange={e => { setFilterCategory(e.target.value); setPage(1); }}
            style={{
              border: '1px solid var(--rs-neutral-300)',
              borderRadius: 'var(--rs-radius)',
              padding: '7px 12px',
              fontSize: '13px',
              color: 'var(--rs-neutral-900)',
              background: 'var(--rs-white)',
              cursor: 'pointer'
            }}
          >
            <option value="">All Categories</option>
            {categories.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
          <select
            value={filterBrand}
            onChange={e => { setFilterBrand(e.target.value); setPage(1); }}
            style={{
              border: '1px solid var(--rs-neutral-300)',
              borderRadius: 'var(--rs-radius)',
              padding: '7px 12px',
              fontSize: '13px',
              color: 'var(--rs-neutral-900)',
              background: 'var(--rs-white)',
              cursor: 'pointer'
            }}
          >
            <option value="">All Brands</option>
            {brands.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}
          </select>
          <button
            onClick={() => { setFormError(''); setModal({ mode: 'create' }); }}
            style={{
              background: 'var(--rs-primary)',
              color: 'var(--rs-white)',
              border: 'none',
              padding: '8px 16px',
              borderRadius: 'var(--rs-radius)',
              fontSize: '13px',
              fontWeight: '500',
              cursor: 'pointer'
            }}
          >
            + Add Product
          </button>
        </div>
      </div>
      <div className="rms-form" style={{ marginBottom: '16px' }}>
        <label>
          Search by name or code
          <input type="search" value={searchText} onChange={e => setSearchText(e.target.value)} />
        </label>
      </div>

      {pageError && (
        <div style={{
          background: 'var(--rs-danger-bg)',
          border: '1px solid var(--rs-danger)',
          color: 'var(--rs-danger)',
          padding: '12px 16px',
          borderRadius: 'var(--rs-radius)',
          marginBottom: '16px',
          fontSize: '13px'
        }}>
          {pageError}
        </div>
      )}

      {loading ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          Loading products...
        </div>
      ) : products.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          <p style={{ fontSize: '16px', margin: 0 }}>No products found</p>
          <p style={{ fontSize: '13px', marginTop: '4px' }}>Create your first product or adjust filters</p>
        </div>
      ) : (
        <div style={{
          background: 'var(--rs-white)',
          borderRadius: 'var(--rs-radius)',
          border: '1px solid var(--rs-neutral-300)',
          overflowX: 'auto'
        }}>
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px' }}>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Product</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Code</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Category</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Brand</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Variants</th>
                <th style={{ textAlign: 'right', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Actions</th>
              </tr>
            </thead>
            <tbody>
              {products.map((product, index) => (
                <tr
                  key={product.id}
                  style={{
                    borderBottom: index < products.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                    transition: 'background 0.15s'
                  }}
                  onMouseEnter={e => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                  onMouseLeave={e => (e.currentTarget.style.background = 'var(--rs-white)')}
                >
                  <td style={{ padding: '12px 16px', fontWeight: '500', color: 'var(--rs-neutral-900)' }}>{product.name}</td>
                  <td style={{ padding: '12px 16px', fontFamily: 'monospace', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>{product.productCode}</td>
                  <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-900)' }}>{product.categoryName}</td>
                  <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)' }}>{product.brandName || '—'}</td>
                  <td style={{ padding: '12px 16px' }}>
                    <button
                      onClick={() => navigate(`/catalog/products/${product.id}/variants`)}
                      style={{
                        background: 'var(--rs-primary-tint)',
                        color: 'var(--rs-primary)',
                        border: 'none',
                        padding: '3px 10px',
                        borderRadius: '4px',
                        fontSize: '12px',
                        fontWeight: '500',
                        cursor: 'pointer'
                      }}
                    >
                      {variantLabel(product.variantCount ?? 0)}
                    </button>
                  </td>
                  <td style={{ padding: '12px 16px', textAlign: 'right' }}>
                    <button
                      onClick={() => { setFormError(''); setModal({ mode: 'edit', product }); }}
                      style={{ color: 'var(--rs-primary)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer', marginRight: '12px' }}
                    >
                      Edit
                    </button>
                    <button
                      onClick={() => navigate(`/catalog/products/${product.id}/variants`)}
                      style={{ color: 'var(--rs-neutral-600)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer', marginRight: '12px' }}
                    >
                      Variants
                    </button>
                    <button
                      onClick={() => handleDeactivate(product.id, product.name)}
                      style={{ color: 'var(--rs-danger)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer' }}
                    >
                      Deactivate
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {!loading && products.length > 0 && (
        <Pager page={page} totalPages={totalPages} totalCount={totalCount} onChange={setPage} />
      )}
      
      {modal && (
        <div style={{
          position: 'fixed',
          inset: 0,
          background: 'rgba(0,0,0,0.4)',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          zIndex: 50,
          padding: '16px'
        }}>
          <div style={{
            background: 'var(--rs-white)',
            borderRadius: 'var(--rs-radius)',
            boxShadow: '0 20px 60px rgba(0,0,0,0.2)',
            width: '100%',
            maxWidth: '520px',
            padding: '24px'
          }}>
            <h2 style={{ fontSize: '16px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 16px 0' }}>
              {modal.mode === 'edit' ? 'Edit Product' : 'New Product'}
            </h2>
            <ProductForm
              initial={modal.mode === 'edit' ? modal.product : undefined}
              categories={categories}
              brands={brands}
                            brandRequired={brandRequired}
              onCreateCategory={createCategory}
              onCreateBrand={createBrand}
              onSubmit={handleSubmit}
              onCancel={() => setModal(null)}
              loading={submitting}
              error={formError}
            />
          </div>
        </div>
      )}
    </div>
  );
}