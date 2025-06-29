import { Customer, CustomerFilters, CustomerSortOptions } from '../types/customer.types';

export class CustomerService {
  private readonly baseUrl: string;

  constructor() {
    this.baseUrl = import.meta.env.VITE_API_BASE_URL || 'https://localhost:7135';
  }

  /**
   * Get auth token from localStorage
   */
  private getAuthToken(): string | null {
    return localStorage.getItem("token");
  }

  /**
   * Build request headers
   */
  private buildHeaders(): HeadersInit {
    const headers: HeadersInit = {
      'Accept': 'application/json',
      'Content-Type': 'application/json',
    };

    const token = this.getAuthToken();
    if (token) {
      headers['Authorization'] = `Bearer ${token}`;
    }

    return headers;
  }

  /**
   * Build query parameters
   */
  private buildQueryParams(filters: CustomerFilters, sort?: CustomerSortOptions): URLSearchParams {
    const queryParams = new URLSearchParams();
    
    if (filters.searchQuery) queryParams.append('search', filters.searchQuery);
    if (filters.isActive !== undefined) queryParams.append('isActive', filters.isActive.toString());
    if (filters.country) queryParams.append('country', filters.country);
    if (filters.city) queryParams.append('city', filters.city);
    
    if (sort) {
      queryParams.append('sortField', sort.field);
      queryParams.append('sortDirection', sort.direction);
    }
    
    return queryParams;
  }

  /**
   * Get all customers with optional filters
   */
  async getCustomers(filters: CustomerFilters = {}, sort: CustomerSortOptions = { field: 'name', direction: 'asc' }): Promise<Customer[]> {
    try {
      const queryParams = this.buildQueryParams(filters, sort);
      const url = `${this.baseUrl}/api/customers?${queryParams.toString()}`;
      
      const response = await fetch(url, {
        method: 'GET',
        headers: this.buildHeaders(),
      });
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error('Error fetching customers:', error);
      throw error;
    }
  }

  /**
   * Get a single customer by ID
   */
  async getCustomerById(id: number): Promise<Customer | null> {
    try {
      const url = `${this.baseUrl}/api/customers/${id}`;
      
      const response = await fetch(url, {
        method: 'GET',
        headers: this.buildHeaders(),
      });
      
      if (response.status === 404) {
        return null;
      }
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error(`Error fetching customer ${id}:`, error);
      throw error;
    }
  }

  /**
   * Create a new customer
   */
  async createCustomer(customer: Partial<Customer>): Promise<Customer> {
    try {
      const url = `${this.baseUrl}/api/customers`;
      
      const response = await fetch(url, {
        method: 'POST',
        headers: this.buildHeaders(),
        body: JSON.stringify(customer),
      });
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error('Error creating customer:', error);
      throw error;
    }
  }

  /**
   * Update an existing customer
   */
  async updateCustomer(id: number, customer: Partial<Customer>): Promise<Customer> {
    try {
      const url = `${this.baseUrl}/api/customers/${id}`;
      
      const response = await fetch(url, {
        method: 'PUT',
        headers: this.buildHeaders(),
        body: JSON.stringify(customer),
      });
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error(`Error updating customer ${id}:`, error);
      throw error;
    }
  }

  /**
   * Delete a customer
   */
  async deleteCustomer(id: number): Promise<boolean> {
    try {
      const url = `${this.baseUrl}/api/customers/${id}`;
      
      const response = await fetch(url, {
        method: 'DELETE',
        headers: this.buildHeaders(),
      });
      
      return response.ok;
    } catch (error) {
      console.error(`Error deleting customer ${id}:`, error);
      throw error;
    }
  }
}

// Export a singleton instance
export const customerService = new CustomerService();
