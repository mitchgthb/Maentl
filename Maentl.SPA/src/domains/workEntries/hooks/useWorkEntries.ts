import { useState, useEffect, useCallback } from 'react';
import { WorkEntry, WorkEntriesFilters, WorkEntriesSortOptions } from '../types/workEntry.types';
import { workEntryService } from '../services/workEntryService';

export interface UseWorkEntriesReturn {
  workEntries: WorkEntry[];
  loading: boolean;
  error: string | null;
  filters: WorkEntriesFilters;
  sort: WorkEntriesSortOptions;
  updateFilters: (newFilters: Partial<WorkEntriesFilters>) => void;
  updateSort: (field: string, direction: 'asc' | 'desc') => void;
  refetch: () => void;
  createWorkEntry: (workEntry: Partial<WorkEntry>) => Promise<boolean>;
  deleteWorkEntry: (id: number) => Promise<boolean>;
  approveWorkEntry: (id: number, approverEmail: string) => Promise<boolean>;
}

export const useWorkEntries = (initialFilters?: WorkEntriesFilters): UseWorkEntriesReturn => {
  const [workEntries, setWorkEntries] = useState<WorkEntry[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [filters, setFilters] = useState<WorkEntriesFilters>(initialFilters || {});
  const [sort, setSort] = useState<WorkEntriesSortOptions>({ field: 'startTime', direction: 'desc' });

  const fetchWorkEntries = useCallback(async (customFilters?: WorkEntriesFilters) => {
    try {
      setLoading(true);
      setError(null);

      const activeFilters = customFilters || filters;
      const entries = await workEntryService.getWorkEntries(activeFilters, sort);
      
      setWorkEntries(entries);
      
      // Update filters state if custom filters were passed
      if (customFilters) {
        setFilters(customFilters);
      }
    } catch (err) {
      console.error('Error fetching work entries:', err);
      if (err instanceof Error) {
        setError(err.message);
      } else {
        setError("An unexpected error occurred");
      }
    } finally {
      setLoading(false);
    }
  }, [filters, sort]);

  const updateFilters = useCallback((newFilters: Partial<WorkEntriesFilters>) => {
    const updatedFilters = { ...filters, ...newFilters };
    setFilters(updatedFilters);
    fetchWorkEntries(updatedFilters);
  }, [filters, fetchWorkEntries]);

  const updateSort = useCallback((field: string, direction: 'asc' | 'desc') => {
    const newSort = { field, direction };
    setSort(newSort);
    // Trigger refetch with new sort
    fetchWorkEntries();
  }, [fetchWorkEntries]);

  const refetch = useCallback(() => {
    fetchWorkEntries();
  }, [fetchWorkEntries]);

  const createWorkEntry = useCallback(async (workEntry: Partial<WorkEntry>): Promise<boolean> => {
    try {
      const success = await workEntryService.createWorkEntry(workEntry);
      if (success) {
        // Refetch to get the updated list
        await fetchWorkEntries();
      }
      return success;
    } catch (error) {
      console.error('Error creating work entry:', error);
      return false;
    }
  }, [fetchWorkEntries]);

  const deleteWorkEntry = useCallback(async (id: number): Promise<boolean> => {
    try {
      const success = await workEntryService.deleteWorkEntry(id);
      if (success) {
        // Refetch to get the updated list
        await fetchWorkEntries();
      }
      return success;
    } catch (error) {
      console.error('Error deleting work entry:', error);
      return false;
    }
  }, [fetchWorkEntries]);

  const approveWorkEntry = useCallback(async (id: number, approverEmail: string): Promise<boolean> => {
    try {
      const success = await workEntryService.approveWorkEntry(id, approverEmail);
      if (success) {
        // Refetch to get the updated list
        await fetchWorkEntries();
      }
      return success;
    } catch (error) {
      console.error('Error approving work entry:', error);
      return false;
    }
  }, [fetchWorkEntries]);

  useEffect(() => {
    fetchWorkEntries();
  }, [fetchWorkEntries]);

  return {
    workEntries,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch,
    createWorkEntry,
    deleteWorkEntry,
    approveWorkEntry,
  };
};
