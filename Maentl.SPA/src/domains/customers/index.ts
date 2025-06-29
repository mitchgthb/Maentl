// Types
export * from './types/customer.types';

// Services
export { customerService, CustomerService } from './services/customerService';

// Hooks
export { useCustomers } from './hooks/useCustomers';
export type { UseCustomersReturn } from './hooks/useCustomers';

// Components
export { CustomerCard } from './components/CustomerCard';
export { CustomerList } from './components/CustomerList';
export { CustomerFilters } from './components/CustomerFilters';
