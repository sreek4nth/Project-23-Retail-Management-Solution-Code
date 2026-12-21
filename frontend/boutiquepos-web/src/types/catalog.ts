// ─── Category ────────────────────────────────────────────────────────────────
export interface Category {
  id: string;
  name: string;
  description?: string;
  isActive: boolean;
  createdAt: string;
  updatedAt?: string;
}

export interface CategoryFormData {
  name: string;
  description?: string;
}

// ─── Brand ───────────────────────────────────────────────────────────────────
export interface Brand {
  id: string;
  name: string;
  description?: string;
  isActive: boolean;
  createdAt: string;
  updatedAt?: string;
}

export interface BrandFormData {
  name: string;
  description?: string;
}

// ─── Product ─────────────────────────────────────────────────────────────────
export interface Product {
  id: string;
  name: string;
  productCode: string;
  categoryId: string;
  categoryName: string;
  brandId?: string;
  brandName?: string;
  description?: string;
  hsnCode?: string;
  gstRate: number;
  isTaxInclusive?: boolean;
  isActive: boolean;
  variantCount?: number;
  createdAt: string;
  updatedAt?: string;
}

// W1 slice 5b-1: GET /api/products/page
export interface ProductPage {
  items: Product[];
  totalCount: number;
  page: number;
  totalPages: number;
}

export interface ProductFormData {
  name: string;
  productCode: string;
  categoryId: string;
  brandId?: string;
  description?: string;
  hsnCode?: string;
  gstRate: number;
  isTaxInclusive?: boolean;
}

// ─── ProductVariant ───────────────────────────────────────────────────────────
export interface ProductVariant {
  id: string;
  productId: string;
  productName?: string;
  sku: string;
  size?: string;
  color?: string;
  // W2 slice 3: null when the user may not see cost (left out by the server).
  costPrice: number | null;
  sellingPrice: number;
  mrp?: number;
  isActive: boolean;
  createdAt: string;
  updatedAt?: string;
}

export interface VariantFormData {
  sku: string;
  size?: string;
  color?: string;
  // W2 slice 3: null on edit = keep the saved cost (user may not see cost).
  costPrice: number | null;
  sellingPrice: number;
  mrp?: number;
}
