import React, { useState } from 'react';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Label } from '@/components/ui/label';
import { Calendar } from '@/components/ui/calendar';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Checkbox } from '@/components/ui/checkbox';
import { CalendarIcon, Search } from 'lucide-react';
import { format } from 'date-fns';
import { cn } from '@/lib/utils';
import { EmailFilters as FiltersType } from '../types/email.types';

interface EmailFiltersProps {
  folders: string[];
  filters: FiltersType;
  onFiltersChange: (filters: Partial<FiltersType>) => void;
  onSearch: () => void;
}

export const EmailFilters: React.FC<EmailFiltersProps> = ({
  folders,
  filters,
  onFiltersChange,
  onSearch,
}) => {
  const [searchQuery, setSearchQuery] = useState(filters.searchQuery || '');

  const handleSearchChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setSearchQuery(e.target.value);
  };

  const handleFolderChange = (folder: string) => {
    onFiltersChange({ folder });
  };

  const handleSearchSubmit = (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    onFiltersChange({ searchQuery });
    onSearch();
  };

  const handleAttachmentsChange = (checked: boolean) => {
    onFiltersChange({ hasAttachments: checked });
  };

  const handleReadStatusChange = (checked: boolean) => {
    onFiltersChange({ isRead: checked });
  };

  return (
    <Card>
      <CardContent className="pt-6">
        <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
          {/* Search */}
          <form onSubmit={handleSearchSubmit} className="md:col-span-2 flex gap-2">
            <div className="flex-1">
              <Input
                placeholder="Search in emails..."
                value={searchQuery}
                onChange={handleSearchChange}
                className="w-full"
              />
            </div>
            <Button type="submit" size="sm">
              <Search className="h-4 w-4 mr-2" />
              Search
            </Button>
          </form>

          {/* Folder select */}
          <div>
            <Label className="mb-2 block">Folder</Label>
            <Select value={filters.folder || 'inbox'} onValueChange={handleFolderChange}>
              <SelectTrigger>
                <SelectValue placeholder="Select folder" />
              </SelectTrigger>
              <SelectContent>
                {folders.map((folder) => (
                  <SelectItem key={folder} value={folder}>{folder}</SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
        </div>

        <div className="grid grid-cols-1 md:grid-cols-3 gap-4 mt-4">
          {/* Date Range */}
          <div>
            <Label className="mb-2 block">From Date</Label>
            <Popover>
              <PopoverTrigger asChild>
                <Button
                  variant="outline"
                  className={cn(
                    "w-full justify-start text-left font-normal",
                    !filters.startDate && "text-muted-foreground"
                  )}
                >
                  <CalendarIcon className="mr-2 h-4 w-4" />
                  {filters.startDate ? format(filters.startDate, "PPP") : "Select date"}
                </Button>
              </PopoverTrigger>
              <PopoverContent className="w-auto p-0">
                <Calendar
                  mode="single"
                  selected={filters.startDate}
                  onSelect={(date) => onFiltersChange({ startDate: date })}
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
                    !filters.endDate && "text-muted-foreground"
                  )}
                >
                  <CalendarIcon className="mr-2 h-4 w-4" />
                  {filters.endDate ? format(filters.endDate, "PPP") : "Select date"}
                </Button>
              </PopoverTrigger>
              <PopoverContent className="w-auto p-0">
                <Calendar
                  mode="single"
                  selected={filters.endDate}
                  onSelect={(date) => onFiltersChange({ endDate: date })}
                  initialFocus
                />
              </PopoverContent>
            </Popover>
          </div>

          <div className="flex flex-col justify-end space-y-2">
            <div className="flex items-center space-x-2">
              <Checkbox 
                id="has-attachments" 
                checked={filters.hasAttachments || false}
                onCheckedChange={handleAttachmentsChange}
              />
              <label
                htmlFor="has-attachments"
                className="text-sm font-medium leading-none peer-disabled:cursor-not-allowed peer-disabled:opacity-70"
              >
                Has Attachments
              </label>
            </div>

            <div className="flex items-center space-x-2">
              <Checkbox 
                id="is-read" 
                checked={filters.isRead || false}
                onCheckedChange={handleReadStatusChange}
              />
              <label
                htmlFor="is-read"
                className="text-sm font-medium leading-none peer-disabled:cursor-not-allowed peer-disabled:opacity-70"
              >
                Read Only
              </label>
            </div>
          </div>
        </div>
      </CardContent>
    </Card>
  );
};
