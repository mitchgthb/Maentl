import React, { useState } from 'react';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Label } from '@/components/ui/label';
import { DocumentFilters as FiltersType } from '../types/document.types';
import { CalendarIcon } from 'lucide-react';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Calendar } from '@/components/ui/calendar';
import { format } from 'date-fns';

interface DocumentFiltersProps {
  filters: FiltersType;
  onFiltersChange: (filters: Partial<FiltersType>) => void;
  onClearFilters: () => void;
  contentTypes?: string[];
  projects?: Array<{ id: number; name: string }>;
  customers?: Array<{ id: number; name: string }>;
}

export const DocumentFilters: React.FC<DocumentFiltersProps> = ({
  filters,
  onFiltersChange,
  onClearFilters,
  contentTypes = [],
  projects = [],
  customers = [],
}) => {
  const [searchQuery, setSearchQuery] = useState(filters.searchQuery || '');
  const [fromDate, setFromDate] = useState<Date | undefined>(
    filters.dateRange?.from ? new Date(filters.dateRange.from) : undefined
  );
  const [toDate, setToDate] = useState<Date | undefined>(
    filters.dateRange?.to ? new Date(filters.dateRange.to) : undefined
  );

  const handleSearchChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setSearchQuery(e.target.value);
  };

  const handleContentTypeChange = (contentType: string | undefined) => {
    onFiltersChange({ contentType });
  };

  const handleProjectChange = (projectId: string | undefined) => {
    onFiltersChange({ projectId: projectId ? parseInt(projectId) : undefined });
  };

  const handleCustomerChange = (customerId: string | undefined) => {
    onFiltersChange({ customerId: customerId ? parseInt(customerId) : undefined });
  };

  const handleFromDateChange = (date: Date | undefined) => {
    setFromDate(date);
    onFiltersChange({
      dateRange: {
        ...filters.dateRange,
        from: date ? format(date, 'yyyy-MM-dd') : undefined
      }
    });
  };

  const handleToDateChange = (date: Date | undefined) => {
    setToDate(date);
    onFiltersChange({
      dateRange: {
        ...filters.dateRange,
        to: date ? format(date, 'yyyy-MM-dd') : undefined
      }
    });
  };

  const handleSearchSubmit = (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    onFiltersChange({ searchQuery });
  };

  const handleClear = () => {
    setSearchQuery('');
    setFromDate(undefined);
    setToDate(undefined);
    onClearFilters();
  };

  return (
    <Card>
      <CardContent className="pt-6">
        {/* Search form */}
        <form onSubmit={handleSearchSubmit} className="flex gap-2 mb-4">
          <div className="flex-1">
            <Input
              placeholder="Search documents..."
              value={searchQuery}
              onChange={handleSearchChange}
              className="w-full"
            />
          </div>
          <Button type="submit" size="sm">
            Search
          </Button>
        </form>

        <div className="grid grid-cols-1 md:grid-cols-4 gap-4">
          {/* Content Type select */}
          <div>
            <Label className="mb-2 block">File Type</Label>
            <Select 
              value={filters.contentType || ''} 
              onValueChange={(val) => handleContentTypeChange(val || undefined)}
            >
              <SelectTrigger>
                <SelectValue placeholder="All types" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">All types</SelectItem>
                {contentTypes.map((type) => (
                  <SelectItem key={type} value={type}>{type}</SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          {/* Project select */}
          <div>
            <Label className="mb-2 block">Project</Label>
            <Select 
              value={filters.projectId?.toString() || ''} 
              onValueChange={(val) => handleProjectChange(val || undefined)}
            >
              <SelectTrigger>
                <SelectValue placeholder="All projects" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">All projects</SelectItem>
                {projects.map((project) => (
                  <SelectItem key={project.id} value={project.id.toString()}>
                    {project.name}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          {/* Customer select */}
          <div>
            <Label className="mb-2 block">Customer</Label>
            <Select 
              value={filters.customerId?.toString() || ''} 
              onValueChange={(val) => handleCustomerChange(val || undefined)}
            >
              <SelectTrigger>
                <SelectValue placeholder="All customers" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">All customers</SelectItem>
                {customers.map((customer) => (
                  <SelectItem key={customer.id} value={customer.id.toString()}>
                    {customer.name}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          {/* Date Range */}
          <div>
            <Label className="mb-2 block">Date Range</Label>
            <div className="flex gap-2">
              <Popover>
                <PopoverTrigger asChild>
                  <Button
                    variant="outline"
                    className="w-full justify-start text-left font-normal"
                  >
                    <CalendarIcon className="mr-2 h-4 w-4" />
                    {fromDate ? format(fromDate, 'PPP') : <span>From date</span>}
                  </Button>
                </PopoverTrigger>
                <PopoverContent className="w-auto p-0">
                  <Calendar
                    mode="single"
                    selected={fromDate}
                    onSelect={handleFromDateChange}
                    initialFocus
                  />
                </PopoverContent>
              </Popover>

              <Popover>
                <PopoverTrigger asChild>
                  <Button
                    variant="outline"
                    className="w-full justify-start text-left font-normal"
                  >
                    <CalendarIcon className="mr-2 h-4 w-4" />
                    {toDate ? format(toDate, 'PPP') : <span>To date</span>}
                  </Button>
                </PopoverTrigger>
                <PopoverContent className="w-auto p-0">
                  <Calendar
                    mode="single"
                    selected={toDate}
                    onSelect={handleToDateChange}
                    initialFocus
                    disabled={(date) => {
                      return fromDate ? date < fromDate : false;
                    }}
                  />
                </PopoverContent>
              </Popover>
            </div>
          </div>
        </div>

        <div className="flex justify-end mt-4">
          <Button variant="outline" size="sm" onClick={handleClear}>
            Clear filters
          </Button>
        </div>
      </CardContent>
    </Card>
  );
};
