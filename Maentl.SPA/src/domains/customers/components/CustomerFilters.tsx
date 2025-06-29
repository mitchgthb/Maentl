import React, { useState } from 'react';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Label } from '@/components/ui/label';
import { Checkbox } from '@/components/ui/checkbox';
import { CustomerFilters as FiltersType } from '../types/customer.types';

interface CustomerFiltersProps {
  filters: FiltersType;
  onFiltersChange: (filters: Partial<FiltersType>) => void;
  onClearFilters: () => void;
  countryOptions?: string[];
  cityOptions?: string[];
}

export const CustomerFilters: React.FC<CustomerFiltersProps> = ({
  filters,
  onFiltersChange,
  onClearFilters,
  countryOptions = [],
  cityOptions = [],
}) => {
  const [searchQuery, setSearchQuery] = useState(filters.searchQuery || '');
  const [showActiveOnly, setShowActiveOnly] = useState(filters.isActive || false);

  const handleSearchChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setSearchQuery(e.target.value);
  };

  const handleCountryChange = (country: string | undefined) => {
    onFiltersChange({ country });
  };

  const handleCityChange = (city: string | undefined) => {
    onFiltersChange({ city });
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
        <div className="grid grid-cols-1 md:grid-cols-4 gap-4">
          {/* Search */}
          <form onSubmit={handleSearchSubmit} className="md:col-span-2 flex gap-2">
            <div className="flex-1">
              <Input
                placeholder="Search customers..."
                value={searchQuery}
                onChange={handleSearchChange}
                className="w-full"
              />
            </div>
            <Button type="submit" size="sm">
              Search
            </Button>
          </form>

          {/* Country select */}
          <div>
            <Label className="mb-2 block">Country</Label>
            <Select 
              value={filters.country || ''} 
              onValueChange={(val) => handleCountryChange(val || undefined)}
            >
              <SelectTrigger>
                <SelectValue placeholder="All countries" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">All countries</SelectItem>
                {countryOptions.map((country) => (
                  <SelectItem key={country} value={country}>{country}</SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          {/* City select */}
          <div>
            <Label className="mb-2 block">City</Label>
            <Select 
              value={filters.city || ''} 
              onValueChange={(val) => handleCityChange(val || undefined)}
            >
              <SelectTrigger>
                <SelectValue placeholder="All cities" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">All cities</SelectItem>
                {cityOptions.map((city) => (
                  <SelectItem key={city} value={city}>{city}</SelectItem>
                ))}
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
              Show active customers only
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
