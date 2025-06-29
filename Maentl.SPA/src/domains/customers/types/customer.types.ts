export interface Customer {
  id: number;
  name: string;
  contactPerson?: string;
  email?: string;
  phone?: string;
  address?: string;
  city?: string;
  postalCode?: string;
  country?: string;
  notes?: string;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface CustomerFilters {
  searchQuery?: string;
  isActive?: boolean;
  country?: string;
  city?: string;
}

export interface CustomerSortOptions {
  field: string;
  direction: 'asc' | 'desc';
}
