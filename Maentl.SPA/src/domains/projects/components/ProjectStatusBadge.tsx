import React from 'react';
import { Badge } from '@/components/ui/badge';
import { ProjectStatus } from '../types/project.types';

interface ProjectStatusBadgeProps {
  status: any; // Accept any type to handle inconsistent data
  className?: string;
}

export const ProjectStatusBadge: React.FC<ProjectStatusBadgeProps> = ({ 
  status, 
  className = '' 
}) => {
  const getStatusBadgeColor = (status: any): string => {
    if (typeof status !== "string") return 'bg-gray-100 text-gray-800';
    
    switch (status.toLowerCase()) {
      case 'active':
        return 'bg-green-100 text-green-800';
      case 'completed':
        return 'bg-blue-100 text-blue-800';
      case 'on-hold':
        return 'bg-yellow-100 text-yellow-800';
      case 'canceled':
        return 'bg-red-100 text-red-800';
      default:
        return 'bg-gray-100 text-gray-800';
    }
  };

  const getStatusText = (status: any): string => {
    if (typeof status !== "string") return 'Unknown';
    return status.charAt(0).toUpperCase() + status.slice(1);
  };

  return (
    <Badge className={`${getStatusBadgeColor(status)} ${className}`}>
      {getStatusText(status)}
    </Badge>
  );
};
