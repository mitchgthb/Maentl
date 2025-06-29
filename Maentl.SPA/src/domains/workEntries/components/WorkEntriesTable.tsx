import React from 'react';
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table';
import { Badge } from '@/components/ui/badge';
import { ArrowUpDown } from 'lucide-react';
import { WorkEntry, WorkEntriesSortOptions } from '../types/workEntry.types';
import { WorkEntryStatusBadge } from './WorkEntryStatusBadge';

interface WorkEntriesTableProps {
  workEntries: WorkEntry[];
  sort: WorkEntriesSortOptions;
  onSort: (field: string) => void;
  onRowClick?: (workEntry: WorkEntry) => void;
}

export const WorkEntriesTable: React.FC<WorkEntriesTableProps> = ({
  workEntries,
  sort,
  onSort,
  onRowClick,
}) => {
  const getSortableHeader = (field: string, label: string) => (
    <div 
      className="flex items-center cursor-pointer hover:text-primary" 
      onClick={() => onSort(field)}
    >
      {label}
      <ArrowUpDown className="ml-2 h-4 w-4" />
      {sort.field === field && (
        <span className="ml-1 text-xs">
          {sort.direction === 'asc' ? '↑' : '↓'}
        </span>
      )}
    </div>
  );

  const formatDate = (dateString: string) => {
    const date = new Date(dateString);
    return {
      date: date.toLocaleDateString(),
      time: date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
    };
  };

  const formatEffort = (effortMinutes?: number) => {
    if (!effortMinutes) return 'Not set';
    const hours = Math.round(effortMinutes / 60);
    return `${hours} hour${hours !== 1 ? 's' : ''}`;
  };

  return (
    <div className="rounded-md border">
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead className="w-[300px]">
              {getSortableHeader('description', 'Description')}
            </TableHead>
            <TableHead>
              {getSortableHeader('projectId', 'Project')}
            </TableHead>
            <TableHead>
              {getSortableHeader('startTime', 'Date')}
            </TableHead>
            <TableHead>
              {getSortableHeader('status', 'Status')}
            </TableHead>
            <TableHead>
              {getSortableHeader('estimatedEffortMinutes', 'Effort')}
            </TableHead>
            <TableHead>
              {getSortableHeader('wordCount', 'Words')}
            </TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {workEntries.length === 0 ? (
            <TableRow>
              <TableCell colSpan={6} className="text-center py-8 text-muted-foreground">
                No work entries found
              </TableCell>
            </TableRow>
          ) : (
            workEntries.map((entry) => {
              const { date, time } = formatDate(entry.startTime);
              
              return (
                <TableRow 
                  key={entry.id} 
                  className="hover:bg-gray-50 cursor-pointer"
                  onClick={() => onRowClick?.(entry)}
                >
                  <TableCell className="font-medium">
                    <div className="max-w-xs overflow-hidden">
                      <div className="truncate" title={entry.description}>
                        {entry.description || 'No description'}
                      </div>
                      <div className="text-xs text-muted-foreground mt-1">
                        {entry.userEmail}
                      </div>
                    </div>
                  </TableCell>
                  
                  <TableCell>
                    <div className="truncate" title={entry.projectId?.toString()}>
                      {entry.projectId || 'Unassigned'}
                    </div>
                  </TableCell>
                  
                  <TableCell>
                    <div className="whitespace-nowrap">
                      <div>{date}</div>
                      <div className="text-xs text-muted-foreground">{time}</div>
                    </div>
                  </TableCell>
                  
                  <TableCell>
                    <WorkEntryStatusBadge status={entry.status} />
                  </TableCell>
                  
                  <TableCell>
                    <div className="whitespace-nowrap">
                      {formatEffort(entry.estimatedEffortMinutes)}
                    </div>
                  </TableCell>
                  
                  <TableCell>
                    <Badge 
                      variant="outline" 
                      className={entry.wordCount ? '' : 'bg-gray-50'}
                    >
                      {entry.wordCount || 'N/A'}
                    </Badge>
                  </TableCell>
                </TableRow>
              );
            })
          )}
        </TableBody>
      </Table>
    </div>
  );
};
