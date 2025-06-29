import { Document, DocumentFilters, DocumentSortOptions } from '../types/document.types';

export class DocumentService {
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
  private buildHeaders(includeContentType: boolean = true): HeadersInit {
    const headers: HeadersInit = {
      'Accept': 'application/json',
    };

    if (includeContentType) {
      headers['Content-Type'] = 'application/json';
    }

    const token = this.getAuthToken();
    if (token) {
      headers['Authorization'] = `Bearer ${token}`;
    }

    return headers;
  }

  /**
   * Build query parameters
   */
  private buildQueryParams(filters: DocumentFilters, sort?: DocumentSortOptions): URLSearchParams {
    const queryParams = new URLSearchParams();
    
    if (filters.searchQuery) queryParams.append('search', filters.searchQuery);
    if (filters.contentType) queryParams.append('contentType', filters.contentType);
    if (filters.workEntryId) queryParams.append('workEntryId', filters.workEntryId.toString());
    if (filters.customerId) queryParams.append('customerId', filters.customerId.toString());
    if (filters.projectId) queryParams.append('projectId', filters.projectId.toString());
    if (filters.uploadedBy) queryParams.append('uploadedBy', filters.uploadedBy);
    if (filters.dateRange?.from) queryParams.append('fromDate', filters.dateRange.from);
    if (filters.dateRange?.to) queryParams.append('toDate', filters.dateRange.to);
    
    if (sort) {
      queryParams.append('sortField', sort.field);
      queryParams.append('sortDirection', sort.direction);
    }
    
    return queryParams;
  }

  /**
   * Get all documents with optional filters
   */
  async getDocuments(filters: DocumentFilters = {}, sort: DocumentSortOptions = { field: 'uploadedAt', direction: 'desc' }): Promise<Document[]> {
    try {
      const queryParams = this.buildQueryParams(filters, sort);
      const url = `${this.baseUrl}/api/documents?${queryParams.toString()}`;
      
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
      console.error('Error fetching documents:', error);
      throw error;
    }
  }

  /**
   * Get a single document by ID
   */
  async getDocumentById(id: number): Promise<Document | null> {
    try {
      const url = `${this.baseUrl}/api/documents/${id}`;
      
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
      console.error(`Error fetching document ${id}:`, error);
      throw error;
    }
  }

  /**
   * Upload a new document
   */
  async uploadDocument(file: File, metadata: Partial<Document>): Promise<Document> {
    try {
      const formData = new FormData();
      formData.append('file', file);
      
      // Add metadata
      if (metadata.description) formData.append('description', metadata.description);
      if (metadata.workEntryId) formData.append('workEntryId', metadata.workEntryId.toString());
      if (metadata.customerId) formData.append('customerId', metadata.customerId.toString());
      if (metadata.projectId) formData.append('projectId', metadata.projectId.toString());
      
      const url = `${this.baseUrl}/api/documents/upload`;
      
      const response = await fetch(url, {
        method: 'POST',
        headers: this.buildHeaders(false), // Don't include Content-Type for FormData
        body: formData,
      });
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error('Error uploading document:', error);
      throw error;
    }
  }

  /**
   * Update document metadata
   */
  async updateDocument(id: number, metadata: Partial<Document>): Promise<Document> {
    try {
      const url = `${this.baseUrl}/api/documents/${id}`;
      
      const response = await fetch(url, {
        method: 'PUT',
        headers: this.buildHeaders(),
        body: JSON.stringify(metadata),
      });
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error(`Error updating document ${id}:`, error);
      throw error;
    }
  }

  /**
   * Delete a document (soft delete)
   */
  async deleteDocument(id: number): Promise<boolean> {
    try {
      const url = `${this.baseUrl}/api/documents/${id}`;
      
      const response = await fetch(url, {
        method: 'DELETE',
        headers: this.buildHeaders(),
      });
      
      return response.ok;
    } catch (error) {
      console.error(`Error deleting document ${id}:`, error);
      throw error;
    }
  }

  /**
   * Get document download URL
   */
  getDownloadUrl(id: number): string {
    return `${this.baseUrl}/api/documents/${id}/download`;
  }
}

// Export a singleton instance
export const documentService = new DocumentService();
