import React from 'react';
import { Card, CardContent, CardFooter } from '@/components/ui/card';
import { Button } from '@/components/ui/button';
import { Badge } from '@/components/ui/badge';
import { Document } from '../types/document.types';
import { FileIcon, Download, Edit, Trash } from 'lucide-react';
import { documentService } from '../services/documentService';

interface DocumentCardProps {
  document: Document;
  onEdit?: (document: Document) => void;
  onDelete?: (document: Document) => void;
}

export const DocumentCard: React.FC<DocumentCardProps> = ({
  document,
  onEdit,
  onDelete,
}) => {
  const formatDate = (dateString: string): string => {
    const date = new Date(dateString);
    return date.toLocaleDateString(undefined, { 
      year: 'numeric', 
      month: 'short', 
      day: 'numeric' 
    });
  };

  const formatSize = (bytes: number): string => {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  };

  const getFileIcon = () => {
    // This could be expanded to show different icons based on file type
    return <FileIcon className="w-8 h-8 text-gray-500" />;
  };

  const getFileTypeColor = (): string => {
    const type = document.contentType.toLowerCase();
    if (type.includes('pdf')) return 'bg-red-100 text-red-800';
    if (type.includes('word') || type.includes('doc')) return 'bg-blue-100 text-blue-800';
    if (type.includes('excel') || type.includes('sheet') || type.includes('csv')) return 'bg-green-100 text-green-800';
    if (type.includes('image')) return 'bg-purple-100 text-purple-800';
    return 'bg-gray-100 text-gray-800';
  };

  const handleDownload = () => {
    const downloadUrl = documentService.getDownloadUrl(document.id);
    window.open(downloadUrl, '_blank');
  };

  return (
    <Card className="hover:shadow-md transition-shadow">
      <CardContent className="p-4">
        <div className="flex items-start space-x-4">
          <div className="bg-gray-100 p-3 rounded-md flex items-center justify-center">
            {getFileIcon()}
          </div>
          
          <div className="flex-1">
            <h3 className="font-medium truncate" title={document.fileName}>
              {document.fileName}
            </h3>
            
            <div className="flex items-center space-x-2 mt-1">
              <Badge className={getFileTypeColor()}>
                {document.contentType.split('/').pop()?.toUpperCase()}
              </Badge>
              
              <span className="text-xs text-gray-500">
                {formatSize(document.size)}
              </span>
            </div>
            
            {document.description && (
              <p className="text-sm text-gray-600 mt-2 line-clamp-2">
                {document.description}
              </p>
            )}
            
            <div className="text-xs text-gray-500 mt-2">
              Uploaded on {formatDate(document.uploadedAt)}
              {document.uploadedBy && <> by {document.uploadedBy}</>}
            </div>
          </div>
        </div>
      </CardContent>
      
      <CardFooter className="pt-0 pb-4 px-4 flex justify-end gap-2">
        <Button variant="ghost" size="sm" onClick={handleDownload}>
          <Download className="h-4 w-4 mr-1" />
          Download
        </Button>
        
        {onEdit && (
          <Button variant="outline" size="sm" onClick={() => onEdit(document)}>
            <Edit className="h-4 w-4 mr-1" />
            Edit
          </Button>
        )}
        
        {onDelete && (
          <Button variant="destructive" size="sm" onClick={() => onDelete(document)}>
            <Trash className="h-4 w-4 mr-1" />
            Delete
          </Button>
        )}
      </CardFooter>
    </Card>
  );
};
