import React from 'react';
import { Badge } from '@/components/ui/badge';
import { Email } from '../types/email.types';

interface EmailListItemProps {
  email: Email;
  onClick: (email: Email) => void;
  isSelected: boolean;
}

export const EmailListItem: React.FC<EmailListItemProps> = ({ 
  email, 
  onClick, 
  isSelected 
}) => {
  const formatDate = (dateString: string) => {
    const date = new Date(dateString);
    const today = new Date();
    
    // If it's today, just show the time
    if (date.toDateString() === today.toDateString()) {
      return date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    }
    
    // Otherwise show the date
    return date.toLocaleDateString([], { month: 'short', day: 'numeric' });
  };

  return (
    <div 
      className={`p-4 border-b cursor-pointer transition-colors ${isSelected ? 'bg-blue-50' : 'hover:bg-gray-50'} ${!email.isRead ? 'font-semibold' : ''}`}
      onClick={() => onClick(email)}
    >
      <div className="flex justify-between items-start mb-2">
        <div className="text-sm">
          <span className="mr-2">{email.sender}</span>
          {!email.isRead && (
            <span className="inline-block h-2 w-2 rounded-full bg-blue-600 ml-1"></span>
          )}
        </div>
        <div className="text-xs text-gray-500">{formatDate(email.receivedAt)}</div>
      </div>
      
      <div className="text-sm font-medium mb-1 truncate">{email.subject}</div>
      
      <div className="text-xs text-gray-500 truncate">
        {email.body.substring(0, 100).trim()}{email.body.length > 100 ? '...' : ''}
      </div>
      
      <div className="mt-2 flex gap-2 items-center">
        {email.hasAttachments && (
          <Badge variant="outline" className="text-xs py-0 h-5">
            <svg className="w-3 h-3 mr-1" xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke="currentColor">
              <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M15.172 7l-6.586 6.586a2 2 0 102.828 2.828l6.414-6.586a4 4 0 00-5.656-5.656l-6.415 6.585a6 6 0 108.486 8.486L20.5 13" />
            </svg>
            Attachment
          </Badge>
        )}
        
        {email.importance === 'high' && (
          <Badge className="text-xs py-0 h-5 bg-red-100 text-red-800 hover:bg-red-200">
            <svg className="w-3 h-3 mr-1" xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke="currentColor">
              <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M12 9v2m0 4h.01m-6.938 4h13.856c1.54 0 2.502-1.667 1.732-3L13.732 4c-.77-1.333-2.694-1.333-3.464 0L3.34 16c-.77 1.333.192 3 1.732 3z" />
            </svg>
            Important
          </Badge>
        )}
        
        <div className="text-xs text-gray-500 ml-auto">
          {email.wordCount ? `${email.wordCount} words` : ''}
        </div>
      </div>
    </div>
  );
};
