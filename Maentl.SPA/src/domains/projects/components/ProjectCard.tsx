import React from 'react';
import { Card, CardHeader, CardContent, CardFooter } from '@/components/ui/card';
import { Button } from '@/components/ui/button';
import { Project } from '../types/project.types';
import { ProjectStatusBadge } from './ProjectStatusBadge';

interface ProjectCardProps {
  project: Project;
  onClick?: (project: Project) => void;
  onEdit?: (project: Project) => void;
  onDelete?: (project: Project) => void;
}

export const ProjectCard: React.FC<ProjectCardProps> = ({
  project,
  onClick,
  onEdit,
  onDelete,
}) => {
  const formatDate = (dateString?: string): string => {
    if (!dateString) return 'N/A';
    const date = new Date(dateString);
    return date.toLocaleDateString();
  };

  const formatCurrency = (amount?: number): string => {
    if (amount === undefined) return 'N/A';
    return new Intl.NumberFormat('en-US', {
      style: 'currency',
      currency: 'USD',
    }).format(amount);
  };

  const handleCardClick = () => {
    if (onClick) onClick(project);
  };

  return (
    <Card className={`hover:shadow-md transition-shadow ${!project.isActive ? 'opacity-60' : ''}`}>
      <CardHeader className="pb-2">
        <div className="flex justify-between items-start">
          <h3 
            className="text-lg font-medium hover:text-primary cursor-pointer" 
            onClick={handleCardClick}
          >
            {project.name}
          </h3>
          <ProjectStatusBadge status={project.status} />
        </div>
        {project.customerName && (
          <div className="text-sm text-gray-500">
            Client: {project.customerName}
          </div>
        )}
      </CardHeader>

      <CardContent className="text-sm">
        {project.description && (
          <p className="mb-4 line-clamp-2">{project.description}</p>
        )}
        
        <div className="grid grid-cols-2 gap-x-4 gap-y-2">
          <div>
            <span className="text-gray-500">Start Date:</span>
            <p>{formatDate(project.startDate)}</p>
          </div>
          <div>
            <span className="text-gray-500">End Date:</span>
            <p>{formatDate(project.endDate)}</p>
          </div>
          {project.budget !== undefined && (
            <div>
              <span className="text-gray-500">Budget:</span>
              <p>{formatCurrency(project.budget)}</p>
            </div>
          )}
          {project.spentBudget !== undefined && (
            <div>
              <span className="text-gray-500">Spent:</span>
              <p>{formatCurrency(project.spentBudget)}</p>
            </div>
          )}
        </div>
      </CardContent>

      <CardFooter className="pt-2 flex justify-end gap-2">
        {onEdit && (
          <Button variant="outline" size="sm" onClick={() => onEdit(project)}>
            Edit
          </Button>
        )}
        {onDelete && (
          <Button variant="destructive" size="sm" onClick={() => onDelete(project)}>
            Delete
          </Button>
        )}
      </CardFooter>
    </Card>
  );
};
