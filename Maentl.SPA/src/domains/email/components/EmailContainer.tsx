import React, { useState, useEffect } from 'react';
import { Card } from '@/components/ui/card';
import { useEmails } from '../hooks/useEmails';
import { EmailFilters } from './EmailFilters';
import { EmailListItem } from './EmailListItem';
import { EmailViewer } from './EmailViewer';
import { Email, EmailAttachment } from '../types/email.types';
import { emailService } from '../services/emailService';

export const EmailContainer: React.FC = () => {
  const [folders, setFolders] = useState<string[]>(['inbox', 'sent', 'drafts', 'deleted']);
  const [selectedEmail, setSelectedEmail] = useState<Email | null>(null);
  const [attachments, setAttachments] = useState<EmailAttachment[]>([]);
  const [loadingAttachments, setLoadingAttachments] = useState(false);
  
  const {
    emails,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch,
    markAsRead
  } = useEmails();

  // Load folders
  useEffect(() => {
    const loadFolders = async () => {
      try {
        const folderList = await emailService.getEmailFolders();
        setFolders(folderList);
      } catch (error) {
        console.error('Error loading folders:', error);
      }
    };
    
    loadFolders();
  }, []);

  // Load attachments when an email is selected
  useEffect(() => {
    if (selectedEmail?.id && selectedEmail?.hasAttachments) {
      setLoadingAttachments(true);
      const loadAttachments = async () => {
        try {
          const result = await emailService.getEmailAttachments(selectedEmail.id);
          setAttachments(result);
        } catch (error) {
          console.error('Error loading attachments:', error);
        } finally {
          setLoadingAttachments(false);
        }
      };
      
      loadAttachments();
    } else {
      setAttachments([]);
    }
  }, [selectedEmail]);

  const handleEmailClick = async (email: Email) => {
    setSelectedEmail(email);
    
    // Mark as read if not already
    if (!email.isRead) {
      await markAsRead(email.id, true);
    }
  };

  const handleCloseEmail = () => {
    setSelectedEmail(null);
    setAttachments([]);
  };

  return (
    <div className="space-y-4">
      <div>
        <h1 className="text-3xl font-bold mb-4">Email</h1>
      </div>
      
      <EmailFilters
        folders={folders}
        filters={filters}
        onFiltersChange={updateFilters}
        onSearch={refetch}
      />
      
      {error && (
        <div className="bg-red-50 border border-red-200 text-red-700 p-4 rounded-md">
          {error}
        </div>
      )}
      
      <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
        <div className="md:col-span-1">
          <Card className="h-[600px] overflow-auto">
            {loading ? (
              <div className="p-8 text-center">
                <div className="animate-spin h-8 w-8 border-4 border-blue-500 border-t-transparent rounded-full mx-auto mb-4"></div>
                <p>Loading emails...</p>
              </div>
            ) : emails.length === 0 ? (
              <div className="p-8 text-center text-gray-500">
                <p>No emails found</p>
              </div>
            ) : (
              <div>
                {emails.map((email) => (
                  <EmailListItem
                    key={email.id}
                    email={email}
                    onClick={handleEmailClick}
                    isSelected={selectedEmail?.id === email.id}
                  />
                ))}
              </div>
            )}
          </Card>
        </div>
        
        <div className="md:col-span-2">
          <EmailViewer
            email={selectedEmail}
            attachments={attachments}
            loading={loadingAttachments}
            onClose={handleCloseEmail}
          />
        </div>
      </div>
    </div>
  );
};
