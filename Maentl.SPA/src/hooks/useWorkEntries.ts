"use client"

import { useState, useEffect, useCallback } from "react"
import { WorkEntry } from "../utils/types"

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

export const useWorkEntries = (initialFilters?: WorkEntriesFilters) => {
  const [workEntries, setWorkEntries] = useState<WorkEntry[]>([])
  const [loading, setLoading] = useState<boolean>(true)
  const [error, setError] = useState<string | null>(null)
  const [filters, setFilters] = useState<WorkEntriesFilters>(initialFilters || {})
  const [sort, setSort] = useState<WorkEntriesSortOptions>({ field: 'startTime', direction: 'desc' })
  
  // Get current user email from localStorage
  const getUserEmail = () => localStorage.getItem("userEmail");

  const fetchWorkEntries = useCallback(async (customFilters?: WorkEntriesFilters) => {
    try {
      setLoading(true)
      setError(null)
      
      const activeFilters = customFilters || filters;
      
      // Build query parameters
      const queryParams = new URLSearchParams();
      const queryParams2 = new URLSearchParams();

      const userEmail = getUserEmail();
      if (!userEmail) throw new Error("No user email in localStorage");
      queryParams2.append('userEmail', userEmail);
      //Apply filters if provided
      if (activeFilters.userEmail) queryParams.append('userEmail', activeFilters.userEmail);
      if (activeFilters.status) queryParams.append('status', activeFilters.status);
      if (activeFilters.projectId) queryParams.append('projectId', activeFilters.projectId);
      if (activeFilters.searchQuery) queryParams.append('search', activeFilters.searchQuery);
      
      if (activeFilters.startDateFrom) {
        queryParams.append('startDateFrom', activeFilters.startDateFrom.toISOString());
      }
      
      if (activeFilters.startDateTo) {
        queryParams.append('startDateTo', activeFilters.startDateTo.toISOString());
      }
      
      // Apply sorting
      queryParams.append('sortField', sort.field);
      queryParams.append('sortDirection', sort.direction);
      
      // Default to current user's entries if no user filter is specified
      if (!activeFilters.userEmail) {
        const currentUserEmail = getUserEmail();
        if (currentUserEmail) {
          queryParams.append('userEmail', currentUserEmail);
        }
      }
      
      // const queryString = queryParams.toString();

      const queryString = queryParams2.toString();


      console.log(queryString);
      // const endpoint = `/api/workentries${queryString ? `?${queryString}` : ''}`;
      // const email = getUserEmail();
      // Use the full URL instead of a relative path
      const apiBaseUrl = import.meta.env.VITE_API_BASE_URL; // Replace with your actual API base URL
      const fullUrl = `${apiBaseUrl}/WorkEntries${queryString ? `?${queryString}` : ''}`;
      // const fullUrl = `${apiBaseUrl}/WorkEntries/${email}`;
      
      console.log('Fetching work entries from full URL:', fullUrl);
      
      const response = await fetch(fullUrl, {
        headers: {
          'Accept': 'application/json',
          // Include auth token if available
          ...localStorage.getItem('token') ? { 'Authorization': `Bearer ${localStorage.getItem('token')}` } : {}
        }
      })

      if (!response.ok) {
        const errorText = await response.text();
        console.error('API Error Response:', errorText);
        throw new Error(`HTTP error! status: ${response.status}. Details: ${errorText.substring(0, 100)}...`)
      }

      const responseText = await response.text();
      console.log('API Response Text (first 100 chars):', responseText.substring(0, 100));
      
      try {
        const data: WorkEntry[] = JSON.parse(responseText);
        setWorkEntries(data);
        
        // Update filters state if custom filters were passed
        if (customFilters) {
          setFilters(customFilters);
        }
      } catch (error) {
        const parseError = error as Error;
        console.error('Error parsing JSON response:', parseError);
        throw new Error(`Invalid JSON response from API: ${parseError.message}`);
      }

    } catch (err) {
      console.error('Error fetching work entries:', err);
      if (err instanceof Error) {
        console.error('Error details:', err.message);
        setError(err.message);
      } else {
        setError("An unexpected error occurred");
      }
    } finally {
      setLoading(false)
    }
  }, [filters, sort])

  const updateFilters = (newFilters: Partial<WorkEntriesFilters>) => {
    const updatedFilters = { ...filters, ...newFilters };
    setFilters(updatedFilters);
    fetchWorkEntries(updatedFilters);
  };
  
  const updateSort = (field: string, direction: 'asc' | 'desc') => {
    const newSort = { field, direction };
    setSort(newSort);
    fetchWorkEntries();
  };

  useEffect(() => {
    fetchWorkEntries()
  }, [fetchWorkEntries])
console.log(workEntries);
  return {
    workEntries,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch: () => fetchWorkEntries(),
  }
}
