import { Project, ProjectFilters, ProjectSortOptions } from '../types/project.types';

export class ProjectService {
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
  private buildQueryParams(filters: ProjectFilters, sort?: ProjectSortOptions): URLSearchParams {
    const queryParams = new URLSearchParams();
    
    if (filters.searchQuery) queryParams.append('search', filters.searchQuery);
    if (filters.status) queryParams.append('status', filters.status);
    if (filters.customerId) queryParams.append('customerId', filters.customerId.toString());
    if (filters.isActive !== undefined) queryParams.append('isActive', filters.isActive.toString());
    
    if (sort) {
      queryParams.append('sortField', sort.field);
      queryParams.append('sortDirection', sort.direction);
    }
    
    return queryParams;
  }

  /**
   * Get all projects with optional filters
   */
  async getProjects(filters: ProjectFilters = {}, sort: ProjectSortOptions = { field: 'name', direction: 'asc' }): Promise<Project[]> {
    try {
      const queryParams = this.buildQueryParams(filters, sort);
      const url = `${this.baseUrl}/api/projects?${queryParams.toString()}`;
      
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
      console.error('Error fetching projects:', error);
      throw error;
    }
  }

  /**
   * Get a single project by ID
   */
  async getProjectById(id: number): Promise<Project | null> {
    try {
      const url = `${this.baseUrl}/api/projects/${id}`;
      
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
      console.error(`Error fetching project ${id}:`, error);
      throw error;
    }
  }

  /**
   * Create a new project
   */
  async createProject(project: Partial<Project>): Promise<Project> {
    try {
      const url = `${this.baseUrl}/api/projects`;
      
      const response = await fetch(url, {
        method: 'POST',
        headers: this.buildHeaders(),
        body: JSON.stringify(project),
      });
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error('Error creating project:', error);
      throw error;
    }
  }

  /**
   * Update an existing project
   */
  async updateProject(id: number, project: Partial<Project>): Promise<Project> {
    try {
      const url = `${this.baseUrl}/api/projects/${id}`;
      
      const response = await fetch(url, {
        method: 'PUT',
        headers: this.buildHeaders(),
        body: JSON.stringify(project),
      });
      
      if (!response.ok) {
        const errorText = await response.text();
        throw new Error(`HTTP ${response.status}: ${errorText}`);
      }
      
      return await response.json();
    } catch (error) {
      console.error(`Error updating project ${id}:`, error);
      throw error;
    }
  }

  /**
   * Delete a project
   */
  async deleteProject(id: number): Promise<boolean> {
    try {
      const url = `${this.baseUrl}/api/projects/${id}`;
      
      const response = await fetch(url, {
        method: 'DELETE',
        headers: this.buildHeaders(),
      });
      
      return response.ok;
    } catch (error) {
      console.error(`Error deleting project ${id}:`, error);
      throw error;
    }
  }
}

// Export a singleton instance
export const projectService = new ProjectService();
