import React from 'react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { EmailActivity } from '../types/email.types';

interface EmailActivityItemProps {
  activity: EmailActivity;
  onClick?: (activity: EmailActivity) => void;
}

export const EmailActivityItem: React.FC<EmailActivityItemProps> = ({ 
  activity, 
  onClick 
}) => {
  const formatDate = (dateString: string) => {
    const date = new Date(dateString);
    return date.toLocaleString([], {
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  };

  const getStatusBadge = (status: string) => {
    switch (status.toLowerCase()) {
      case 'new':
        return <Badge className="bg-blue-100 text-blue-800">New</Badge>;
      case 'processed':
        return <Badge className="bg-green-100 text-green-800">Processed</Badge>;
      case 'failed':
        return <Badge className="bg-red-100 text-red-800">Failed</Badge>;
      case 'ignored':
        return <Badge className="bg-gray-100 text-gray-800">Ignored</Badge>;
      default:
        return <Badge className="bg-gray-100 text-gray-800">{status}</Badge>;
    }
  };

  const handleClick = () => {
    if (onClick) onClick(activity);
  };

  return (
    <div className="p-4 border-b hover:bg-gray-50">
      <div className="flex justify-between items-start mb-2">
        <div className="text-sm font-medium">
          {activity.subject}
        </div>
        <div className="text-xs text-gray-500">
          {formatDate(activity.receivedAt)}
        </div>
      </div>
      
      <div className="text-xs text-gray-500 mb-3 truncate">
        From: {activity.sender}
      </div>
      
      <div className="text-xs text-gray-500 mb-3 line-clamp-2">
        {activity.body.substring(0, 150)}...
      </div>
      
      <div className="flex justify-between items-center">
        <div className="flex gap-2 items-center">
          {getStatusBadge(activity.status)}
          {activity.wordCount && (
            <Badge variant="outline" className="text-xs">
              {activity.wordCount} words
            </Badge>
          )}
        </div>
        
        {onClick && (
          <Button size="sm" variant="outline" onClick={handleClick}>
            View Details
          </Button>
        )}
      </div>
    </div>
  );
};
