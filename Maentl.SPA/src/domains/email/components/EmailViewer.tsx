import React from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardFooter, CardHeader } from '@/components/ui/card';
import { Separator } from '@/components/ui/separator';
import { Badge } from '@/components/ui/badge';
import { Email, EmailAttachment } from '../types/email.types';

interface EmailViewerProps {
  email: Email | null;
  attachments?: EmailAttachment[];
  onClose: () => void;
  onCreateWorkEntry?: (email: Email) => void;
  loading: boolean;
}

export const EmailViewer: React.FC<EmailViewerProps> = ({
  email,
  attachments = [],
  onClose,
  onCreateWorkEntry,
  loading,
}) => {
  if (loading) {
    return (
      <Card className="h-full">
        <CardContent className="pt-6">
          <div className="animate-pulse space-y-4">
            <div className="h-4 bg-gray-200 rounded w-3/4"></div>
            <div className="h-4 bg-gray-200 rounded w-1/2"></div>
            <div className="h-4 bg-gray-200 rounded w-full"></div>
            <div className="h-4 bg-gray-200 rounded w-full"></div>
            <div className="h-4 bg-gray-200 rounded w-2/3"></div>
          </div>
        </CardContent>
      </Card>
    );
  }

  if (!email) {
    return (
      <Card className="h-full flex items-center justify-center">
        <CardContent>
          <div className="text-center py-12">
            <p className="text-gray-500">Select an email to view</p>
          </div>
        </CardContent>
      </Card>
    );
  }

  const formatDate = (dateString: string) => {
    const date = new Date(dateString);
    return date.toLocaleString([], {
      year: 'numeric',
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  };

  return (
    <Card className="h-full flex flex-col">
      <CardHeader className="pb-3">
        <div className="flex justify-between items-start">
          <div>
            <h3 className="text-lg font-semibold">{email.subject}</h3>
            <div className="text-sm text-gray-500 mt-1">
              From: {email.sender}
            </div>
          </div>
          <div className="flex gap-2">
            {onCreateWorkEntry && (
              <Button 
                variant="secondary" 
                size="sm"
                onClick={() => onCreateWorkEntry(email)}
              >
                Create Work Entry
              </Button>
            )}
            <Button 
              variant="outline" 
              size="sm"
              onClick={onClose}
            >
              Close
            </Button>
          </div>
        </div>
        <div className="text-sm text-gray-500 mt-1">
          {formatDate(email.receivedAt)}
        </div>

        {/* Information badges */}
        <div className="flex gap-2 mt-3">
          {email.hasAttachments && (
            <Badge variant="outline">
              {attachments.length} Attachment{attachments.length !== 1 ? 's' : ''}
            </Badge>
          )}
          {email.importance === 'high' && (
            <Badge variant="destructive">
              Important
            </Badge>
          )}
          <Badge variant="secondary">
            {email.folderPath}
          </Badge>
          {email.wordCount && (
            <Badge variant="outline">
              {email.wordCount} words
            </Badge>
          )}
        </div>
      </CardHeader>

      <Separator />

      <CardContent className="flex-grow overflow-auto py-4">
        <div className="prose max-w-none">
          {/* Use a safer approach to render HTML content */}
          <div className="whitespace-pre-line">{email.body}</div>
        </div>
      </CardContent>

      {attachments.length > 0 && (
        <>
          <Separator />
          <CardFooter className="flex-col items-start py-4">
            <h4 className="font-medium mb-2">Attachments:</h4>
            <div className="w-full grid grid-cols-1 md:grid-cols-2 gap-2">
              {attachments.map((attachment) => (
                <div 
                  key={attachment.id} 
                  className="flex items-center p-2 border rounded-md"
                >
                  <div className="bg-gray-100 p-2 rounded mr-2">
                    📎
                  </div>
                  <div className="flex-1 min-w-0">
                    <div className="truncate">{attachment.fileName}</div>
                    <div className="text-xs text-gray-500">
                      {(attachment.size / 1024).toFixed(0)} KB
                    </div>
                  </div>
                  <Button variant="ghost" size="sm">
                    Download
                  </Button>
                </div>
              ))}
            </div>
          </CardFooter>
        </>
      )}
    </Card>
  );
};
