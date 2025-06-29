import { useState, useEffect, useCallback } from 'react';
import { EmailActivity } from '../types/email.types';
import { emailService } from '../services/emailService';

export interface UseEmailActivitiesReturn {
  emailActivities: EmailActivity[];
  loading: boolean;
  error: string | null;
  refetch: () => void;
  startSync: (folder?: string) => Promise<boolean>;
  isSyncing: boolean;
}

export const useEmailActivities = (): UseEmailActivitiesReturn => {
  const [emailActivities, setEmailActivities] = useState<EmailActivity[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [isSyncing, setIsSyncing] = useState<boolean>(false);

  const fetchEmailActivities = useCallback(async () => {
    try {
      setLoading(true);
      setError(null);

      const activities = await emailService.getEmailActivities();
      setEmailActivities(activities);
    } catch (err) {
      console.error('Error fetching email activities:', err);
      if (err instanceof Error) {
        setError(err.message);
      } else {
        setError("An unexpected error occurred");
      }
    } finally {
      setLoading(false);
    }
  }, []);

  const startSync = useCallback(async (folder: string = 'inbox'): Promise<boolean> => {
    try {
      setIsSyncing(true);
      const success = await emailService.startEmailSync(folder);
      
      if (success) {
        // Poll for changes after a short delay
        setTimeout(() => {
          fetchEmailActivities();
          setIsSyncing(false);
        }, 2000);
      } else {
        setIsSyncing(false);
      }
      
      return success;
    } catch (error) {
      console.error('Error starting email sync:', error);
      setIsSyncing(false);
      return false;
    }
  }, [fetchEmailActivities]);

  useEffect(() => {
    fetchEmailActivities();
  }, [fetchEmailActivities]);

  return {
    emailActivities,
    loading,
    error,
    refetch: fetchEmailActivities,
    startSync,
    isSyncing
  };
};
