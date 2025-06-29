import { useState, useEffect, useCallback } from 'react';
import { Project, ProjectFilters, ProjectSortOptions } from '../types/project.types';
import { projectService } from '../services/projectService';

export interface UseProjectsReturn {
  projects: Project[];
  loading: boolean;
  error: string | null;
  filters: ProjectFilters;
  sort: ProjectSortOptions;
  updateFilters: (newFilters: Partial<ProjectFilters>) => void;
  updateSort: (field: string, direction: 'asc' | 'desc') => void;
  refetch: () => void;
  createProject: (project: Partial<Project>) => Promise<Project | null>;
  updateProject: (id: number, project: Partial<Project>) => Promise<Project | null>;
  deleteProject: (id: number) => Promise<boolean>;
}

export const useProjects = (initialFilters?: ProjectFilters): UseProjectsReturn => {
  const [projects, setProjects] = useState<Project[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [filters, setFilters] = useState<ProjectFilters>(initialFilters || {});
  const [sort, setSort] = useState<ProjectSortOptions>({ field: 'name', direction: 'asc' });

  const fetchProjects = useCallback(async (customFilters?: ProjectFilters) => {
    try {
      setLoading(true);
      setError(null);

      const activeFilters = customFilters || filters;
      const result = await projectService.getProjects(activeFilters, sort);
      
      setProjects(result);
      
      // Update filters state if custom filters were passed
      if (customFilters) {
        setFilters(customFilters);
      }
    } catch (err) {
      console.error('Error fetching projects:', err);
      if (err instanceof Error) {
        setError(err.message);
      } else {
        setError("An unexpected error occurred");
      }
    } finally {
      setLoading(false);
    }
  }, [filters, sort]);

  const updateFilters = useCallback((newFilters: Partial<ProjectFilters>) => {
    const updatedFilters = { ...filters, ...newFilters };
    setFilters(updatedFilters);
    fetchProjects(updatedFilters);
  }, [filters, fetchProjects]);

  const updateSort = useCallback((field: string, direction: 'asc' | 'desc') => {
    const newSort = { field, direction };
    setSort(newSort);
    // Trigger refetch with new sort
    fetchProjects();
  }, [fetchProjects]);

  const refetch = useCallback(() => {
    fetchProjects();
  }, [fetchProjects]);

  const createProject = useCallback(async (project: Partial<Project>): Promise<Project | null> => {
    try {
      const result = await projectService.createProject(project);
      await fetchProjects();
      return result;
    } catch (error) {
      console.error('Error creating project:', error);
      return null;
    }
  }, [fetchProjects]);

  const updateProject = useCallback(async (id: number, project: Partial<Project>): Promise<Project | null> => {
    try {
      const result = await projectService.updateProject(id, project);
      await fetchProjects();
      return result;
    } catch (error) {
      console.error(`Error updating project ${id}:`, error);
      return null;
    }
  }, [fetchProjects]);

  const deleteProject = useCallback(async (id: number): Promise<boolean> => {
    try {
      const success = await projectService.deleteProject(id);
      if (success) {
        await fetchProjects();
      }
      return success;
    } catch (error) {
      console.error(`Error deleting project ${id}:`, error);
      return false;
    }
  }, [fetchProjects]);

  useEffect(() => {
    fetchProjects();
  }, [fetchProjects]);

  return {
    projects,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch,
    createProject,
    updateProject,
    deleteProject,
  };
};
