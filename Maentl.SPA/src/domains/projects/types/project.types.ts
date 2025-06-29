export interface Project {
  id: number;
  name: string;
  description?: string;
  customerId?: number;
  customerName?: string;
  startDate?: string;
  endDate?: string;
  status: ProjectStatus;
  budget?: number;
  spentBudget?: number;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

export type ProjectStatus = 'active' | 'completed' | 'on-hold' | 'canceled';

export interface ProjectFilters {
  searchQuery?: string;
  status?: ProjectStatus;
  customerId?: number;
  isActive?: boolean;
}

export interface ProjectSortOptions {
  field: string;
  direction: 'asc' | 'desc';
}
