export interface WorkEntry {
  id: number;
  userEmail: string;
  sourceType: string;
  sourceReference: string;
  startTime: string;
  endTime: string;
  effortHours: number;
  effortMethod: string;
  workType: string;
  status: string;
  description: string;
  internalComment: string;
  isBillable: boolean;
  isApproved: boolean;
  approvedBy: string;
  approvedAt: string;
  projectId: number;
  customerId: string;
  wordCount?: number;
  estimatedEffortMinutes?: number;
}

export interface WorkEntriesFilters {
  userEmail?: string;
  status?: string;
  startDateFrom?: Date;
  startDateTo?: Date;
  projectId?: string;
  searchQuery?: string;
}

export interface WorkEntriesSortOptions {
  field: string;
  direction: 'asc' | 'desc';
}

export interface WorkEntriesApiResponse {
  data: WorkEntry[];
  total: number;
  page: number;
  pageSize: number;
}

export type WorkEntryStatus = 'completed' | 'in-progress' | 'planned' | 'canceled';
