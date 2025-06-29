import { Email, EmailAttachment, EmailActivity, EmailFilters, EmailSortOptions } from '../types/email.types';

export class EmailService {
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
  private buildQueryParams(filters: EmailFilters, sort?: EmailSortOptions): URLSearchParams {
    const queryParams = new URLSearchParams();
    
    // Add filters
    if (filters.folder) queryParams.append('folder', filters.folder);
    if (filters.searchQuery) queryParams.append('search', filters.searchQuery);
    if (filters.hasAttachments !== undefined) queryParams.append('hasAttachments', filters.hasAttachments.toString());
    if (filters.isRead !== undefined) queryParams.append('isRead', filters.isRead.toString());
    
    if (filters.startDate) {
      queryParams.append('startDate', filters.startDate.toISOString());
    }
    
    if (filters.endDate) {
      queryParams.append('endDate', filters.endDate.toISOString());
    }
    
    // Add sorting
    if (sort) {
      queryParams.append('sortBy', sort.field);
      queryParams.append('sortDirection', sort.direction);
    }
    
    return queryParams;
  }

  /**
   * Get email folders
   */
  async getEmailFolders(): Promise<string[]> {
    try {
      const userEmail = this.getUserEmail();
      if (!userEmail) throw new Error('User email not found');
      
      const url = `${this.baseUrl}/api/email/folders?userEmail=${encodeURIComponent(userEmail)}`;
      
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
      console.error('Error fetching email folders:', error);
      throw error;
    }
  }

  /**
   * Fetch emails from a folder
   */
  async getEmails(filters: EmailFilters, sort: EmailSortOptions = { field: 'receivedAt', direction: 'desc' }): Promise<Email[]> {
    try {
      const userEmail = this.getUserEmail();
      if (!userEmail) throw new Error('User email not found');
      
      const queryParams = this.buildQueryParams(filters, sort);
      queryParams.append('userEmail', userEmail);
      
      const url = `${this.baseUrl}/api/email?${queryParams.toString()}`;
      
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
      console.error('Error fetching emails:', error);
      throw error;
    }
  }

  /**
   * Get a single email by ID
   */
  async getEmailById(id: number): Promise<Email | null> {
    try {
      const url = `${this.baseUrl}/api/email/${id}`;
      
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
      console.error(`Error fetching email ${id}:`, error);
      throw error;
    }
  }

  /**
   * Get email attachments
   */
  async getEmailAttachments(emailId: number): Promise<EmailAttachment[]> {
    try {
      const url = `${this.baseUrl}/api/email/${emailId}/attachments`;
      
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
      console.error(`Error fetching email attachments for email ${emailId}:`, error);
      throw error;
    }
  }

  /**
   * Fetch email activities
   */
  async getEmailActivities(): Promise<EmailActivity[]> {
    try {
      const userEmail = this.getUserEmail();
      if (!userEmail) throw new Error('User email not found');
      
      const url = `${this.baseUrl}/api/emailactivities?userEmail=${encodeURIComponent(userEmail)}`;
      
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
      console.error('Error fetching email activities:', error);
      throw error;
    }
  }

  /**
   * Start email sync process
   */
  async startEmailSync(folder: string = 'inbox'): Promise<boolean> {
    try {
      const userEmail = this.getUserEmail();
      if (!userEmail) throw new Error('User email not found');
      
      const url = `${this.baseUrl}/api/emailactivities/sync`;
      
      const response = await fetch(url, {
        method: 'POST',
        headers: this.buildHeaders(),
        body: JSON.stringify({
          userEmail,
          folder
        })
      });
      
      return response.ok;
    } catch (error) {
      console.error('Error starting email sync:', error);
      throw error;
    }
  }

  /**
   * Mark email as read/unread
   */
  async markEmailReadStatus(emailId: number, isRead: boolean): Promise<boolean> {
    try {
      const url = `${this.baseUrl}/api/email/${emailId}/read?isRead=${isRead}`;
      
      const response = await fetch(url, {
        method: 'PUT',
        headers: this.buildHeaders(),
      });
      
      return response.ok;
    } catch (error) {
      console.error(`Error updating read status for email ${emailId}:`, error);
      throw error;
    }
  }
}

// Export a singleton instance
export const emailService = new EmailService();
