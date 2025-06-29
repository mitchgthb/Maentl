import { WorkEntry, WorkEntriesFilters, WorkEntriesSortOptions } from '../types/workEntry.types';

export class WorkEntryService {
  private readonly baseUrl: string;

  constructor() {
    this.baseUrl = import.meta.env.VITE_API_BASE_URL || 'https://localhost:7135';
  }

  /**
   * Get current user email from localStorage
   */
  private getUserEmail(): string | null {
    return localStorage.getItem("userEmail");
  }

  /**
   * Get auth token from localStorage
   */
  private getAuthToken(): string | null {
    return localStorage.getItem("token");
  }

  /**
   * Build query parameters for API request
   */
  private buildQueryParams(filters: WorkEntriesFilters, sort: WorkEntriesSortOptions): URLSearchParams {
    const queryParams = new URLSearchParams();

    // Always require user email
    const userEmail = this.getUserEmail();
    if (!userEmail) {
      throw new Error("No user email found in localStorage");
    }

    // Use provided userEmail filter or default to current user
    const emailToUse = filters.userEmail || userEmail;
    queryParams.append('userEmail', emailToUse);

    // Apply other filters
    if (filters.status) queryParams.append('status', filters.status);
    if (filters.projectId) queryParams.append('projectId', filters.projectId);
    if (filters.searchQuery) queryParams.append('search', filters.searchQuery);

    if (filters.startDateFrom) {
      queryParams.append('startDateFrom', filters.startDateFrom.toISOString());
    }

    if (filters.startDateTo) {
      queryParams.append('startDateTo', filters.startDateTo.toISOString());
    }

    // Apply sorting
    queryParams.append('sortField', sort.field);
    queryParams.append('sortDirection', sort.direction);

    return queryParams;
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
   * Fetch work entries with filters and sorting
   */
  async getWorkEntries(
    filters: WorkEntriesFilters = {},
    sort: WorkEntriesSortOptions = { field: 'startTime', direction: 'desc' }
  ): Promise<WorkEntry[]> {
    try {
      const queryParams = this.buildQueryParams(filters, sort);
      const url = `${this.baseUrl}/api/WorkEntries?${queryParams.toString()}`;

      console.log('Fetching work entries from:', url);

      const response = await fetch(url, {
        method: 'GET',
        headers: this.buildHeaders(),
      });

      if (!response.ok) {
        const errorText = await response.text();
        console.error('API Error Response:', errorText);
        throw new Error(`HTTP ${response.status}: ${errorText.substring(0, 100)}...`);
      }

      const responseText = await response.text();
      console.log('API Response (first 100 chars):', responseText.substring(0, 100));

      try {
        const data: WorkEntry[] = JSON.parse(responseText);
        return data;
      } catch (parseError) {
        console.error('Error parsing JSON response:', parseError);
        throw new Error(`Invalid JSON response from API: ${(parseError as Error).message}`);
      }
    } catch (error) {
      console.error('Error fetching work entries:', error);
      throw error;
    }
  }

  /**
   * Get a single work entry by ID
   */
  async getWorkEntryById(id: number): Promise<WorkEntry | null> {
    try {
      const url = `${this.baseUrl}/api/WorkEntries/${id}`;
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

      const data: WorkEntry = await response.json();
      return data;
    } catch (error) {
      console.error(`Error fetching work entry ${id}:`, error);
      throw error;
    }
  }

  /**
   * Create a new work entry
   */
  async createWorkEntry(workEntry: Partial<WorkEntry>): Promise<boolean> {
    try {
      const url = `${this.baseUrl}/api/WorkEntries`;
      const response = await fetch(url, {
        method: 'POST',
        headers: this.buildHeaders(),
        body: JSON.stringify(workEntry),
      });

      return response.ok;
    } catch (error) {
      console.error('Error creating work entry:', error);
      throw error;
    }
  }

  /**
   * Delete a work entry
   */
  async deleteWorkEntry(id: number): Promise<boolean> {
    try {
      const url = `${this.baseUrl}/api/WorkEntries/${id}`;
      const response = await fetch(url, {
        method: 'DELETE',
        headers: this.buildHeaders(),
      });

      return response.ok;
    } catch (error) {
      console.error(`Error deleting work entry ${id}:`, error);
      throw error;
    }
  }

  /**
   * Approve a work entry
   */
  async approveWorkEntry(id: number, approverEmail: string): Promise<boolean> {
    try {
      const url = `${this.baseUrl}/api/WorkEntries/${id}/approve?approverEmail=${encodeURIComponent(approverEmail)}`;
      const response = await fetch(url, {
        method: 'POST',
        headers: this.buildHeaders(),
      });

      return response.ok;
    } catch (error) {
      console.error(`Error approving work entry ${id}:`, error);
      throw error;
    }
  }
}

// Export a singleton instance
export const workEntryService = new WorkEntryService();
