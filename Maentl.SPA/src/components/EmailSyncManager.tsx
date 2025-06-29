import React, { useEffect, useState } from 'react';
import { fetchAndProcessEmails } from '../services/api';
import { useAuth } from '../context/AuthContext';

// Component that runs email sync operations after login
// This component doesn't render anything visible, it just performs the sync
const EmailSyncManager: React.FC = () => {
  const { isAuthenticated, loading, account } = useAuth();
  const [syncStatus, setSyncStatus] = useState<'idle' | 'syncing' | 'completed' | 'failed'>('idle');
  const [syncError, setSyncError] = useState<string | null>(null);
  const [syncResult, setSyncResult] = useState<{totalEmails: number, processedItems: any[]} | null>(null);
  
  // Run as soon as authentication is complete
  useEffect(() => {
    const syncEmails = async () => {
      // Only run if authenticated and not currently syncing
      if (!isAuthenticated || loading || syncStatus === 'syncing') {
        return;
      }

      // Don't sync if we've already completed or failed
      if (syncStatus === 'completed' || syncStatus === 'failed') {
        return;
      }
      
      try {
        setSyncStatus('syncing');
        console.log(` Auto-syncing emails after login for ${account?.username || 'user'}...`);
        
        // Small delay to ensure auth tokens are fully propagated
        await new Promise(resolve => setTimeout(resolve, 500));
        
        const result = await fetchAndProcessEmails();
        console.log(` Auto-sync complete! Fetched ${result.totalEmails} emails, processed ${result.processedItems.length} items`);
        
        setSyncResult(result);
        setSyncStatus('completed');
      } catch (error: any) {
        console.error(' Auto-sync failed:', error);
        setSyncError(error.message);
        setSyncStatus('failed');
        
        // Retry once after 3 seconds if the first attempt fails
        setTimeout(() => {
          setSyncStatus(prev => {
            if (prev === 'failed') {
              console.log(' Retrying email sync after failure...');
              return 'idle'; // Reset to trigger a retry
            }
            return prev;
          });
        }, 3000);
      }
    };
    
    // Start syncing soon after auth state changes
    const timer = setTimeout(syncEmails, 1000);
    return () => clearTimeout(timer);
  }, [isAuthenticated, loading, account, syncStatus]);
  
  // This component doesn't render anything visible
  return null;
};

export default EmailSyncManager;
