import React from 'react';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Button } from '@/components/ui/button';
import { RefreshCw } from 'lucide-react';
import { useWorkEntries } from '../hooks/useWorkEntries';
import { WorkEntryFilters } from './WorkEntryFilters';
import { WorkEntriesTable } from './WorkEntriesTable';
import { WorkEntry, WorkEntriesFilters as FilterType } from '../types/workEntry.types';

interface WorkEntriesContainerProps {
  initialFilters?: FilterType;
  onWorkEntryClick?: (workEntry: WorkEntry) => void;
  showCreateButton?: boolean;
  onCreateClick?: () => void;
}

export const WorkEntriesContainer: React.FC<WorkEntriesContainerProps> = ({
  initialFilters,
  onWorkEntryClick,
  showCreateButton = false,
  onCreateClick,
}) => {
  const {
    workEntries,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch,
  } = useWorkEntries(initialFilters);

  const handleSort = (field: string) => {
    const direction = sort.field === field && sort.direction === 'asc' ? 'desc' : 'asc';
    updateSort(field, direction);
  };

  const handleClearFilters = () => {
    updateFilters({
      status: undefined,
      searchQuery: undefined,
      startDateFrom: undefined,
      startDateTo: undefined,
    });
  };

  // Loading state
  if (loading) {
    return (
      <div className="space-y-6">
        <div className="flex items-center justify-between">
          <h1 className="text-3xl font-bold">Work Entries</h1>
        </div>
        <div className="bg-white rounded-md p-8 shadow-sm">
          <div className="flex items-center justify-center h-40">
            <div className="flex flex-col items-center">
              <RefreshCw className="h-8 w-8 animate-spin text-primary mb-2" />
              <span className="text-lg">Loading work entries...</span>
            </div>
          </div>
        </div>
      </div>
    );
  }

  // Error state
  if (error) {
    return (
      <div className="space-y-6">
        <div className="flex items-center justify-between">
          <h1 className="text-3xl font-bold">Work Entries</h1>
          <Button onClick={refetch} variant="outline" size="sm">
            <RefreshCw className="mr-2 h-4 w-4" />
            Retry
          </Button>
        </div>
        <div className="bg-red-50 border border-red-200 rounded-md p-4">
          <div className="text-red-700">Error: {error}</div>
        </div>
      </div>
    );
  }

  // Empty state
  if (workEntries.length === 0) {
    return (
      <div className="space-y-6">
        <div className="flex items-center justify-between">
          <h1 className="text-3xl font-bold">Work Entries</h1>
          <div className="flex gap-2">
            {showCreateButton && (
              <Button onClick={onCreateClick}>
                Create Work Entry
              </Button>
            )}
            <Button onClick={refetch} variant="outline" size="sm">
              <RefreshCw className="mr-2 h-4 w-4" />
              Refresh
            </Button>
          </div>
        </div>
        
        <WorkEntryFilters
          filters={filters}
          onFiltersChange={updateFilters}
          onClearFilters={handleClearFilters}
        />
        
        <div className="bg-white rounded-md p-8 shadow-sm text-center">
          <div className="py-12">
            <p className="text-lg text-gray-500 mb-4">No work entries found</p>
            <p className="text-sm text-gray-400 mb-6">
              Try changing your filters or create a new work entry
            </p>
            {showCreateButton && (
              <Button variant="outline" onClick={onCreateClick}>
                Create Work Entry
              </Button>
            )}
          </div>
        </div>
      </div>
    );
  }

  // Main view with data
  return (
    <div className="space-y-6">
      <div className="flex items-center justify-between">
        <h1 className="text-3xl font-bold">Work Entries</h1>
        <div className="flex gap-2">
          {showCreateButton && (
            <Button onClick={onCreateClick}>
              Create Work Entry
            </Button>
          )}
          <Button onClick={refetch} variant="outline" size="sm">
            <RefreshCw className="mr-2 h-4 w-4" />
            Refresh
          </Button>
        </div>
      </div>

      <WorkEntryFilters
        filters={filters}
        onFiltersChange={updateFilters}
        onClearFilters={handleClearFilters}
      />

      <Card>
        <CardHeader>
          <CardTitle>Work Entries ({workEntries.length})</CardTitle>
        </CardHeader>
        <CardContent>
          <WorkEntriesTable
            workEntries={workEntries}
            sort={sort}
            onSort={handleSort}
            onRowClick={onWorkEntryClick}
          />
        </CardContent>
      </Card>
    </div>
  );
};
