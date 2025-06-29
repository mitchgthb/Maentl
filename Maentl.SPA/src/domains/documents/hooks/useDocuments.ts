import { useState, useEffect, useCallback } from 'react';
import { Document, DocumentFilters, DocumentSortOptions } from '../types/document.types';
import { documentService } from '../services/documentService';

export interface UseDocumentsReturn {
  documents: Document[];
  loading: boolean;
  error: string | null;
  filters: DocumentFilters;
  sort: DocumentSortOptions;
  updateFilters: (newFilters: Partial<DocumentFilters>) => void;
  updateSort: (field: string, direction: 'asc' | 'desc') => void;
  refetch: () => void;
  uploadDocument: (file: File, metadata: Partial<Document>) => Promise<Document | null>;
  updateDocument: (id: number, metadata: Partial<Document>) => Promise<Document | null>;
  deleteDocument: (id: number) => Promise<boolean>;
}

export const useDocuments = (initialFilters?: DocumentFilters): UseDocumentsReturn => {
  const [documents, setDocuments] = useState<Document[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [filters, setFilters] = useState<DocumentFilters>(initialFilters || {});
  const [sort, setSort] = useState<DocumentSortOptions>({ field: 'uploadedAt', direction: 'desc' });

  const fetchDocuments = useCallback(async (customFilters?: DocumentFilters) => {
    try {
      setLoading(true);
      setError(null);

      const activeFilters = customFilters || filters;
      const result = await documentService.getDocuments(activeFilters, sort);
      
      setDocuments(result);
      
      // Update filters state if custom filters were passed
      if (customFilters) {
        setFilters(customFilters);
      }
    } catch (err) {
      console.error('Error fetching documents:', err);
      if (err instanceof Error) {
        setError(err.message);
      } else {
        setError("An unexpected error occurred");
      }
    } finally {
      setLoading(false);
    }
  }, [filters, sort]);

  const updateFilters = useCallback((newFilters: Partial<DocumentFilters>) => {
    const updatedFilters = { ...filters, ...newFilters };
    setFilters(updatedFilters);
    fetchDocuments(updatedFilters);
  }, [filters, fetchDocuments]);

  const updateSort = useCallback((field: string, direction: 'asc' | 'desc') => {
    const newSort = { field, direction };
    setSort(newSort);
    // Trigger refetch with new sort
    fetchDocuments();
  }, [fetchDocuments]);

  const refetch = useCallback(() => {
    fetchDocuments();
  }, [fetchDocuments]);

  const uploadDocument = useCallback(async (file: File, metadata: Partial<Document>): Promise<Document | null> => {
    try {
      const result = await documentService.uploadDocument(file, metadata);
      await fetchDocuments();
      return result;
    } catch (error) {
      console.error('Error uploading document:', error);
      return null;
    }
  }, [fetchDocuments]);

  const updateDocument = useCallback(async (id: number, metadata: Partial<Document>): Promise<Document | null> => {
    try {
      const result = await documentService.updateDocument(id, metadata);
      await fetchDocuments();
      return result;
    } catch (error) {
      console.error(`Error updating document ${id}:`, error);
      return null;
    }
  }, [fetchDocuments]);

  const deleteDocument = useCallback(async (id: number): Promise<boolean> => {
    try {
      const success = await documentService.deleteDocument(id);
      if (success) {
        await fetchDocuments();
      }
      return success;
    } catch (error) {
      console.error(`Error deleting document ${id}:`, error);
      return false;
    }
  }, [fetchDocuments]);

  useEffect(() => {
    fetchDocuments();
  }, [fetchDocuments]);

  return {
    documents,
    loading,
    error,
    filters,
    sort,
    updateFilters,
    updateSort,
    refetch,
    uploadDocument,
    updateDocument,
    deleteDocument,
  };
};
