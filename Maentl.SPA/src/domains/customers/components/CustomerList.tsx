import React from 'react';
import { Customer } from '../types/customer.types';
import { CustomerCard } from './CustomerCard';

interface CustomerListProps {
  customers: Customer[];
  loading: boolean;
  onCustomerClick?: (customer: Customer) => void;
  onEditCustomer?: (customer: Customer) => void;
  onDeleteCustomer?: (customer: Customer) => void;
}

export const CustomerList: React.FC<CustomerListProps> = ({
  customers,
  loading,
  onCustomerClick,
  onEditCustomer,
  onDeleteCustomer,
}) => {
  if (loading) {
    return (
      <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
        {[...Array(6)].map((_, i) => (
          <div key={i} className="animate-pulse">
            <div className="bg-gray-200 h-40 rounded-md w-full"></div>
          </div>
        ))}
      </div>
    );
  }

  if (customers.length === 0) {
    return (
      <div className="text-center p-8 bg-gray-50 rounded-md">
        <h3 className="text-lg font-medium text-gray-600">No customers found</h3>
        <p className="text-gray-500">Try adjusting your filters or create a new customer.</p>
      </div>
    );
  }

  return (
    <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
      {customers.map((customer) => (
        <CustomerCard
          key={customer.id}
          customer={customer}
          onClick={onCustomerClick}
          onEdit={onEditCustomer}
          onDelete={onDeleteCustomer}
        />
      ))}
    </div>
  );
};
