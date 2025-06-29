import React, { useState } from 'react';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Label } from '@/components/ui/label';
import { Calendar } from '@/components/ui/calendar';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Button } from '@/components/ui/button';
import { CalendarIcon, FilterIcon } from 'lucide-react';
import { format } from 'date-fns';
import { cn } from '@/lib/utils';
import { WorkEntriesFilters } from '../types/workEntry.types';

interface WorkEntryFiltersProps {
  filters: WorkEntriesFilters;
  onFiltersChange: (filters: Partial<WorkEntriesFilters>) => void;
  onClearFilters: () => void;
}

export const WorkEntryFilters: React.FC<WorkEntryFiltersProps> = ({
  filters,
  onFiltersChange,
  onClearFilters,
}) => {
  const [startDateFrom, setStartDateFrom] = useState<Date | undefined>(filters.startDateFrom);
  const [startDateTo, setStartDateTo] = useState<Date | undefined>(filters.startDateTo);
  const [searchQuery, setSearchQuery] = useState<string>(filters.searchQuery || '');

  const handleStatusChange = (value: string) => {
    onFiltersChange({ status: value || undefined });
  };

  const handleApplyFilters = () => {
    onFiltersChange({
      searchQuery: searchQuery || undefined,
      startDateFrom,
      startDateTo,
    });
  };

  const handleClearFilters = () => {
    setSearchQuery('');
    setStartDateFrom(undefined);
    setStartDateTo(undefined);
    onClearFilters();
  };

  return (
    <Card className="mb-6">
      <CardHeader>
        <div className="flex items-center">
          <FilterIcon className="h-5 w-5 mr-2" />
          <CardTitle>Filters</CardTitle>
        </div>
      </CardHeader>
      <CardContent>
        <div className="grid grid-cols-1 md:grid-cols-3 gap-4 mb-4">
          <div>
            <Label className="mb-2 block">Status</Label>
            <Select value={filters.status || ''} onValueChange={handleStatusChange}>
              <SelectTrigger>
                <SelectValue placeholder="All statuses" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">All statuses</SelectItem>
                <SelectItem value="completed">Completed</SelectItem>
                <SelectItem value="in-progress">In Progress</SelectItem>
                <SelectItem value="planned">Planned</SelectItem>
                <SelectItem value="canceled">Canceled</SelectItem>
              </SelectContent>
            </Select>
          </div>
          
          <div>
            <Label className="mb-2 block">From Date</Label>
            <Popover>
              <PopoverTrigger asChild>
                <Button
                  variant="outline"
                  className={cn(
                    "w-full justify-start text-left font-normal",
                    !startDateFrom && "text-muted-foreground"
                  )}
                >
                  <CalendarIcon className="mr-2 h-4 w-4" />
                  {startDateFrom ? format(startDateFrom, "PPP") : "Select date"}
                </Button>
              </PopoverTrigger>
              <PopoverContent className="w-auto p-0">
                <Calendar
                  mode="single"
                  selected={startDateFrom}
                  onSelect={setStartDateFrom}
                  initialFocus
                />
              </PopoverContent>
            </Popover>
          </div>
          
          <div>
            <Label className="mb-2 block">To Date</Label>
            <Popover>
              <PopoverTrigger asChild>
                <Button
                  variant="outline"
                  className={cn(
                    "w-full justify-start text-left font-normal",
                    !startDateTo && "text-muted-foreground"
                  )}
                >
                  <CalendarIcon className="mr-2 h-4 w-4" />
                  {startDateTo ? format(startDateTo, "PPP") : "Select date"}
                </Button>
              </PopoverTrigger>
              <PopoverContent className="w-auto p-0">
                <Calendar
                  mode="single"
                  selected={startDateTo}
                  onSelect={setStartDateTo}
                  initialFocus
                />
              </PopoverContent>
            </Popover>
          </div>
        </div>
        
        <div className="grid grid-cols-1 md:grid-cols-3 gap-4 mb-4">
          <div className="md:col-span-2">
            <Label className="mb-2 block">Search</Label>
            <Input 
              placeholder="Search by description or content..." 
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
            />
          </div>
          
          <div className="flex items-end gap-2">
            <Button onClick={handleApplyFilters} className="flex-1">
              Apply Filters
            </Button>
            <Button onClick={handleClearFilters} variant="outline" className="flex-1">
              Clear
            </Button>
          </div>
        </div>
      </CardContent>
    </Card>
  );
};
