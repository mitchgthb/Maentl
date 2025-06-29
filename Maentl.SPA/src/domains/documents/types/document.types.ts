export interface Document {
  id: number;
  fileName: string;
  contentType: string;
  size: number;
  description?: string;
  path?: string;
  url?: string;
  workEntryId?: number;
  customerId?: number;
  projectId?: number;
  uploadedAt: string;
  uploadedBy?: string;
  isDeleted: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface DocumentFilters {
  searchQuery?: string;
  contentType?: string;
  workEntryId?: number;
  customerId?: number;
  projectId?: number;
  uploadedBy?: string;
  dateRange?: {
    from?: string;
    to?: string;
  };
}

export interface DocumentSortOptions {
  field: string;
  direction: 'asc' | 'desc';
}
