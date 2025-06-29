import React from 'react';
import { Badge } from '@/components/ui/badge';
import { WorkEntryStatus } from '../types/workEntry.types';

interface WorkEntryStatusBadgeProps {
  status: any; // Accept any type to handle inconsistent data
  className?: string;
}

export const WorkEntryStatusBadge: React.FC<WorkEntryStatusBadgeProps> = ({ 
  status, 
  className = '' 
}) => {
  const getStatusBadgeColor = (status: any): string => {
    if (typeof status !== "string") return 'bg-gray-100 text-gray-800';
    
    switch (status.toLowerCase()) {
      case 'completed':
        return 'bg-green-100 text-green-800';
      case 'in-progress':
        return 'bg-blue-100 text-blue-800';
      case 'planned':
        return 'bg-yellow-100 text-yellow-800';
      case 'canceled':
        return 'bg-red-100 text-red-800';
      default:
        return 'bg-gray-100 text-gray-800';
    }
  };

  const getStatusText = (status: any): string => {
    if (typeof status !== "string") return 'Unknown';
    return status;
  };

  return (
    <Badge className={`${getStatusBadgeColor(status)} ${className}`}>
      {getStatusText(status)}
    </Badge>
  );
};
