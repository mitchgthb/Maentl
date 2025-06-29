import React, { useState, useRef } from 'react';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { Label } from '@/components/ui/label';
import { Card, CardContent, CardFooter, CardHeader, CardTitle } from '@/components/ui/card';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Document } from '../types/document.types';
import { UploadCloud, X } from 'lucide-react';

interface DocumentUploadProps {
  onUpload: (file: File, metadata: Partial<Document>) => Promise<Document | null>;
  projects?: Array<{ id: number; name: string }>;
  customers?: Array<{ id: number; name: string }>;
  workEntries?: Array<{ id: number; description: string }>;
}

export const DocumentUpload: React.FC<DocumentUploadProps> = ({
  onUpload,
  projects = [],
  customers = [],
  workEntries = [],
}) => {
  const [file, setFile] = useState<File | null>(null);
  const [description, setDescription] = useState('');
  const [projectId, setProjectId] = useState<number | undefined>();
  const [customerId, setCustomerId] = useState<number | undefined>();
  const [workEntryId, setWorkEntryId] = useState<number | undefined>();
  const [uploading, setUploading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    if (e.target.files && e.target.files[0]) {
      setFile(e.target.files[0]);
      setError(null);
    }
  };

  const handleSubmit = async (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (!file) {
      setError('Please select a file to upload');
      return;
    }

    try {
      setUploading(true);
      setError(null);

      // Prepare metadata
      const metadata: Partial<Document> = {
        description,
        projectId,
        customerId,
        workEntryId,
      };

      await onUpload(file, metadata);
      
      // Reset form after successful upload
      setFile(null);
      setDescription('');
      setProjectId(undefined);
      setCustomerId(undefined);
      setWorkEntryId(undefined);
      
      // Reset file input
      if (fileInputRef.current) {
        fileInputRef.current.value = '';
      }
      
    } catch (err) {
      console.error('Upload error:', err);
      setError(err instanceof Error ? err.message : 'An error occurred during upload');
    } finally {
      setUploading(false);
    }
  };

  const clearFile = () => {
    setFile(null);
    if (fileInputRef.current) {
      fileInputRef.current.value = '';
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle>Upload Document</CardTitle>
      </CardHeader>
      <form onSubmit={handleSubmit}>
        <CardContent className="space-y-4">
          {/* File selection */}
          <div>
            <Label htmlFor="file-upload">File</Label>
            <div className="mt-1">
              {!file ? (
                <div className="border-2 border-dashed border-gray-300 rounded-md p-6 flex flex-col items-center">
                  <UploadCloud className="h-8 w-8 text-gray-400" />
                  <p className="mt-2 text-sm text-gray-600">Click or drag file to upload</p>
                  <input
                    id="file-upload"
                    name="file-upload"
                    type="file"
                    className="sr-only"
                    onChange={handleFileChange}
                    ref={fileInputRef}
                  />
                  <Button
                    type="button"
                    variant="outline"
                    className="mt-4"
                    onClick={() => fileInputRef.current?.click()}
                  >
                    Select File
                  </Button>
                </div>
              ) : (
                <div className="flex items-center justify-between bg-gray-50 p-3 rounded-md">
                  <div className="flex items-center">
                    <UploadCloud className="h-5 w-5 text-gray-400 mr-2" />
                    <div className="text-sm truncate max-w-[200px]" title={file.name}>
                      {file.name}
                    </div>
                    <div className="text-xs text-gray-500 ml-2">
                      ({(file.size / 1024).toFixed(1)} KB)
                    </div>
                  </div>
                  <button
                    type="button"
                    className="text-gray-500 hover:text-gray-700"
                    onClick={clearFile}
                  >
                    <X className="h-4 w-4" />
                  </button>
                </div>
              )}
            </div>
          </div>

          {/* Description */}
          <div className="space-y-2">
            <Label htmlFor="description">Description</Label>
            <Textarea
              id="description"
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="Enter a description for the document"
            />
          </div>

          {/* Project selection */}
          <div className="space-y-2">
            <Label htmlFor="project">Project</Label>
            <Select 
              value={projectId?.toString() || ''} 
              onValueChange={(val) => setProjectId(val ? parseInt(val) : undefined)}
            >
              <SelectTrigger id="project">
                <SelectValue placeholder="Select a project" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">None</SelectItem>
                {projects.map((project) => (
                  <SelectItem key={project.id} value={project.id.toString()}>
                    {project.name}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          {/* Customer selection */}
          <div className="space-y-2">
            <Label htmlFor="customer">Customer</Label>
            <Select 
              value={customerId?.toString() || ''} 
              onValueChange={(val) => setCustomerId(val ? parseInt(val) : undefined)}
            >
              <SelectTrigger id="customer">
                <SelectValue placeholder="Select a customer" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">None</SelectItem>
                {customers.map((customer) => (
                  <SelectItem key={customer.id} value={customer.id.toString()}>
                    {customer.name}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          {/* Work Entry selection */}
          <div className="space-y-2">
            <Label htmlFor="workEntry">Work Entry</Label>
            <Select 
              value={workEntryId?.toString() || ''} 
              onValueChange={(val) => setWorkEntryId(val ? parseInt(val) : undefined)}
            >
              <SelectTrigger id="workEntry">
                <SelectValue placeholder="Select a work entry" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="">None</SelectItem>
                {workEntries.map((entry) => (
                  <SelectItem key={entry.id} value={entry.id.toString()}>
                    {entry.description.substring(0, 50)}...
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          {error && (
            <div className="bg-red-50 border border-red-200 text-red-700 p-3 rounded-md text-sm">
              {error}
            </div>
          )}
        </CardContent>

        <CardFooter className="flex justify-end gap-2">
          <Button 
            type="submit" 
            disabled={uploading || !file}
          >
            {uploading ? 'Uploading...' : 'Upload'}
          </Button>
        </CardFooter>
      </form>
    </Card>
  );
};
