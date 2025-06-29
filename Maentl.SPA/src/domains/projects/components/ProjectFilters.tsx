import React, { useState } from 'react';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Label } from '@/components/ui/label';
import { Checkbox } from '@/components/ui/checkbox';
import { ProjectFilters as FiltersType } from '../types/project.types';

interface ProjectFiltersProps {
  filters: FiltersType;
  onFiltersChange: (filters: Partial<FiltersType>) => void;
  onClearFilters: () => void;
}

export const ProjectFilters: React.FC<ProjectFiltersProps> = ({
  filters,
  onFiltersChange,
  onClearFilters,
}) => {
  const [searchQuery, setSearchQuery] = useState(filters.searchQuery || '');
  const [showActiveOnly, setShowActiveOnly] = useState(filters.isActive || false);

  const handleSearchChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setSearchQuery(e.target.value);
  };

  const handleStatusChange = (status: string | undefined) => {
    onFiltersChange({ status: status as any });
  };

  const handleActiveChange = (checked: boolean) => {
    setShowActiveOnly(checked);
    onFiltersChange({ isActive: checked });
  };

  const handleSearchSubmit = (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    onFiltersChange({ searchQuery });
  };

  const handleClear = () => {
    setSearchQuery('');
    setShowActiveOnly(false);
    onClearFilters();
  };

  return (
    <Card>
      <CardContent className="pt-6">
        <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
          {/* Search */}
          <form onSubmit={handleSearchSubmit} className="md:col-span-2 flex gap-2">
            <div className="flex-1">
              <Input
                placeholder="Search projects..."
                value={searchQuery}
                onChange={handleSearchChange}
                className="w-full"
              />
            </div>
            <Button type="submit" size="sm">
              Search
            </Button>
          </form>

          {/* Status select */}
          <div>
            <Label className="mb-2 block">Status</Label>
            <Select 
              value={filters.status || ''} 
              onValueChange={(val) => handleStatusChange(val || undefined)}
            >
              <SelectTrigger>
                <SelectValue placeholder="All statuses" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">All statuses</SelectItem>
                <SelectItem value="active">Active</SelectItem>
                <SelectItem value="completed">Completed</SelectItem>
                <SelectItem value="on-hold">On Hold</SelectItem>
                <SelectItem value="canceled">Canceled</SelectItem>
              </SelectContent>
            </Select>
          </div>
        </div>

        <div className="flex justify-between items-center mt-4">
          <div className="flex items-center space-x-2">
            <Checkbox 
              id="active-only" 
              checked={showActiveOnly}
              onCheckedChange={handleActiveChange}
            />
            <label
              htmlFor="active-only"
              className="text-sm font-medium leading-none peer-disabled:cursor-not-allowed peer-disabled:opacity-70"
            >
              Show active projects only
            </label>
          </div>

          <Button variant="outline" size="sm" onClick={handleClear}>
            Clear filters
          </Button>
        </div>
      </CardContent>
    </Card>
  );
};
