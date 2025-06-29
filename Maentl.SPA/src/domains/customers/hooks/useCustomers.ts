import { useState, useEffect, useCallback } from 'react';
import { Customer, CustomerFilters, CustomerSortOptions } from '../types/customer.types';
import { customerService } from '../services/customerService';

export interface UseCustomersReturn {
  customers: Customer[];
  loading: boolean;
  error: string | null;
  filters: CustomerFilters;
  sort: CustomerSortOptions;
  updateFilters: (newFilters: Partial<CustomerFilters>) => void;
  updateSort: (field: string, direction: 'asc' | 'desc') => void;
  refetch: () => void;
  createCustomer: (customer: Partial<Customer>) => Promise<Customer | null>;
  updateCustomer: (id: number, customer: Partial<Customer>) => Promise<Customer | null>;
  deleteCustomer: (id: number) => Promise<boolean>;
}

export const useCustomers = (initialFilters?: CustomerFilters): UseCustomersReturn => {
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [filters, setFilters] = useState<CustomerFilters>(initialFilters || {});
  const [sort, setSort] = useState<CustomerSortOptions>({ field: 'name', direction: 'asc' });

  const fetchCustomers = useCallback(async (customFilters?: CustomerFilters) => {
    try {
      setLoading(true);
      setError(null);

      const activeFilters = customFilters || filters;
      const result = await customerService.getCustomers(activeFilters, sort);
      
      setCustomers(result);
      
      // Update filters state if custom filters were passed
      if (customFilters) {
        setFilters(customFilters);
      }
    } catch (err) {
      console.error('Error fetching customers:', err);
      if (err instanceof Error) {
        setError(err.message);
      } else {
        setError("An unexpected error occurred");
      }
    } finally {
      setLoading(false);
    }
  }, [filters, sort]);

  const updateFilters = useCallback((newFilters: Partial<CustomerFilters>) => {
    const updatedFilters = { ...filters, ...newFilters };
    setFilters(updatedFilters);
    fetchCustomers(updatedFilters);
  }, [filters, fetchCustomers]);

  const updateSort = useCallback((field: string, direction: 'asc' | 'desc') => {
    const newSort = { field, direction };
    setSort(newSort);
    // Trigger refetch with new sort
    fetchCustomers();
  }, [fetchCustomers]);

  const refetch = useCallback(() => {
    fetchCustomers();
  }, [fetchCustomers]);

  const createCustomer = useCallback(async (customer: Partial<Customer>): Promise<Customer | null> => {
    try {
      const result = await customerService.createCustomer(customer);
      await fetchCustomers();
      return result;
    } catch (error) {
      console.error('Error creating customer:', error);
      return null;
    }
  }, [fetchCustomers]);

  const updateCustomer = useCallback(async (id: number, customer: Partial<Customer>): Promise<Customer | null> => {
    try {
      const result = await customerService.updateCustomer(id, customer);
      await fetchCustomers();
      return result;
    } catch (error) {
      console.error(`Error updating customer ${id}:`, error);
      return null;
    }
  }, [fetchCustomers]);

  const deleteCustomer = useCallback(async (id: number): Promise<boolean> => {
    try {
      const success = await customerService.deleteCustomer(id);
      if (success) {
        await fetchCustomers();
      }
      return success;
    } catch (error) {
      console.error(`Error deleting customer ${id}:`, error);
      return false;
    }
  }, [fetchCustomers]);

  useEffect(() => {
    fetchCustomers();
  }, [fetchCustomers]);

  return {
    customers,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch,
    createCustomer,
    updateCustomer,
    deleteCustomer,
  };
};
