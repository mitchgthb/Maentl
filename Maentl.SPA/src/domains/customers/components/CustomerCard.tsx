import React from 'react';
import { Card, CardHeader, CardContent, CardFooter } from '@/components/ui/card';
import { Button } from '@/components/ui/button';
import { Customer } from '../types/customer.types';
import { Badge } from '@/components/ui/badge';
import { Mail, Phone, MapPin } from 'lucide-react';

interface CustomerCardProps {
  customer: Customer;
  onClick?: (customer: Customer) => void;
  onEdit?: (customer: Customer) => void;
  onDelete?: (customer: Customer) => void;
}

export const CustomerCard: React.FC<CustomerCardProps> = ({
  customer,
  onClick,
  onEdit,
  onDelete,
}) => {
  const handleCardClick = () => {
    if (onClick) onClick(customer);
  };

  return (
    <Card className={`hover:shadow-md transition-shadow ${!customer.isActive ? 'opacity-60' : ''}`}>
      <CardHeader className="pb-2">
        <div className="flex justify-between items-start">
          <h3 
            className="text-lg font-medium hover:text-primary cursor-pointer" 
            onClick={handleCardClick}
          >
            {customer.name}
          </h3>
          
          <Badge className={customer.isActive ? 'bg-green-100 text-green-800' : 'bg-gray-100 text-gray-800'}>
            {customer.isActive ? 'Active' : 'Inactive'}
          </Badge>
        </div>
        {customer.contactPerson && (
          <div className="text-sm text-gray-500">
            Contact: {customer.contactPerson}
          </div>
        )}
      </CardHeader>

      <CardContent className="text-sm space-y-2">
        {customer.email && (
          <div className="flex items-center gap-2">
            <Mail className="h-4 w-4 text-gray-500" />
            <a 
              href={`mailto:${customer.email}`} 
              className="text-blue-600 hover:underline"
              onClick={(e) => e.stopPropagation()}
            >
              {customer.email}
            </a>
          </div>
        )}
        
        {customer.phone && (
          <div className="flex items-center gap-2">
            <Phone className="h-4 w-4 text-gray-500" />
            <a 
              href={`tel:${customer.phone}`}
              className="text-blue-600 hover:underline"
              onClick={(e) => e.stopPropagation()}
            >
              {customer.phone}
            </a>
          </div>
        )}
        
        {(customer.city || customer.country) && (
          <div className="flex items-center gap-2">
            <MapPin className="h-4 w-4 text-gray-500" />
            <span>
              {[customer.city, customer.country]
                .filter(Boolean)
                .join(', ')}
            </span>
          </div>
        )}

        {customer.notes && (
          <div className="mt-2 text-gray-600 line-clamp-2">
            {customer.notes}
          </div>
        )}
      </CardContent>

      <CardFooter className="pt-2 flex justify-end gap-2">
        {onEdit && (
          <Button variant="outline" size="sm" onClick={(e) => {
            e.stopPropagation();
            onEdit(customer);
          }}>
            Edit
          </Button>
        )}
        {onDelete && (
          <Button variant="destructive" size="sm" onClick={(e) => {
            e.stopPropagation();
            onDelete(customer);
          }}>
            Delete
          </Button>
        )}
      </CardFooter>
    </Card>
  );
};
