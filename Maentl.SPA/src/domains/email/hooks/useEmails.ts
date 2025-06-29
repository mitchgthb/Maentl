import { useState, useEffect, useCallback } from 'react';
import { Email, EmailFilters, EmailSortOptions } from '../types/email.types';
import { emailService } from '../services/emailService';

export interface UseEmailsReturn {
  emails: Email[];
  loading: boolean;
  error: string | null;
  filters: EmailFilters;
  sort: EmailSortOptions;
  updateFilters: (newFilters: Partial<EmailFilters>) => void;
  updateSort: (field: string, direction: 'asc' | 'desc') => void;
  refetch: () => void;
  markAsRead: (emailId: number, isRead: boolean) => Promise<boolean>;
}

export const useEmails = (initialFilters?: EmailFilters): UseEmailsReturn => {
  const [emails, setEmails] = useState<Email[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [filters, setFilters] = useState<EmailFilters>(initialFilters || { folder: 'inbox' });
  const [sort, setSort] = useState<EmailSortOptions>({ field: 'receivedAt', direction: 'desc' });

  const fetchEmails = useCallback(async (customFilters?: EmailFilters) => {
    try {
      setLoading(true);
      setError(null);

      const activeFilters = customFilters || filters;
      const result = await emailService.getEmails(activeFilters, sort);
      
      setEmails(result);
      
      // Update filters state if custom filters were passed
      if (customFilters) {
        setFilters(customFilters);
      }
    } catch (err) {
      console.error('Error fetching emails:', err);
      if (err instanceof Error) {
        setError(err.message);
      } else {
        setError("An unexpected error occurred");
      }
    } finally {
      setLoading(false);
    }
  }, [filters, sort]);

  const updateFilters = useCallback((newFilters: Partial<EmailFilters>) => {
    const updatedFilters = { ...filters, ...newFilters };
    setFilters(updatedFilters);
    fetchEmails(updatedFilters);
  }, [filters, fetchEmails]);

  const updateSort = useCallback((field: string, direction: 'asc' | 'desc') => {
    const newSort = { field, direction };
    setSort(newSort);
    // Trigger refetch with new sort
    fetchEmails();
  }, [fetchEmails]);

  const refetch = useCallback(() => {
    fetchEmails();
  }, [fetchEmails]);

  const markAsRead = useCallback(async (emailId: number, isRead: boolean): Promise<boolean> => {
    try {
      const success = await emailService.markEmailReadStatus(emailId, isRead);
      if (success) {
        // Update the local state
        setEmails(emails => emails.map(email => 
          email.id === emailId ? { ...email, isRead } : email
        ));
      }
      return success;
    } catch (error) {
      console.error(`Error marking email ${emailId} as ${isRead ? 'read' : 'unread'}:`, error);
      return false;
    }
  }, []);

  useEffect(() => {
    fetchEmails();
  }, [fetchEmails]);

  return {
    emails,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch,
    markAsRead,
  };
};
