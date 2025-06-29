import React from 'react';
import { Document } from '../types/document.types';
import { DocumentCard } from './DocumentCard';

interface DocumentListProps {
  documents: Document[];
  loading: boolean;
  onEditDocument?: (document: Document) => void;
  onDeleteDocument?: (document: Document) => void;
}

export const DocumentList: React.FC<DocumentListProps> = ({
  documents,
  loading,
  onEditDocument,
  onDeleteDocument,
}) => {
  if (loading) {
    return (
      <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
        {[...Array(4)].map((_, i) => (
          <div key={i} className="animate-pulse">
            <div className="bg-gray-200 h-32 rounded-md w-full"></div>
          </div>
        ))}
      </div>
    );
  }

  if (documents.length === 0) {
    return (
      <div className="text-center p-8 bg-gray-50 rounded-md">
        <h3 className="text-lg font-medium text-gray-600">No documents found</h3>
        <p className="text-gray-500">Try adjusting your filters or upload a new document.</p>
      </div>
    );
  }

  return (
    <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
      {documents.map((document) => (
        <DocumentCard
          key={document.id}
          document={document}
          onEdit={onEditDocument}
          onDelete={onDeleteDocument}
        />
      ))}
    </div>
  );
};
