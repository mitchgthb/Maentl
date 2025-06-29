import React, { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Label } from '@/components/ui/label';
import { Card, CardContent } from '@/components/ui/card';
import { Inbox, RefreshCw } from 'lucide-react';

interface EmailSyncManagerProps {
  folders: string[];
  onSync: (folder: string) => Promise<boolean>;
  isSyncing: boolean;
}

export const EmailSyncManager: React.FC<EmailSyncManagerProps> = ({
  folders,
  onSync,
  isSyncing,
}) => {
  const [selectedFolder, setSelectedFolder] = useState<string>(folders[0] || 'inbox');
  const [lastSynced, setLastSynced] = useState<string | null>(null);

  const handleSync = async () => {
    const success = await onSync(selectedFolder);
    if (success) {
      setLastSynced(new Date().toLocaleString());
    }
  };

  return (
    <Card>
      <CardContent className="pt-6">
        <div className="flex flex-col space-y-4">
          <div className="flex items-center space-x-2">
            <Inbox className="h-5 w-5 text-primary" />
            <h3 className="text-lg font-medium">Email Sync</h3>
          </div>

          <div className="space-y-2">
            <Label htmlFor="folder-select">Select Folder</Label>
            <Select value={selectedFolder} onValueChange={setSelectedFolder}>
              <SelectTrigger id="folder-select">
                <SelectValue placeholder="Select a folder" />
              </SelectTrigger>
              <SelectContent>
                {folders.map((folder) => (
                  <SelectItem key={folder} value={folder}>
                    {folder}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          <Button onClick={handleSync} disabled={isSyncing} className="w-full">
            {isSyncing ? (
              <>
                <RefreshCw className="h-4 w-4 mr-2 animate-spin" />
                Syncing...
              </>
            ) : (
              <>Sync Emails</>
            )}
          </Button>

          {lastSynced && (
            <div className="text-xs text-gray-500 text-center">
              Last synced: {lastSynced}
            </div>
          )}
        </div>
      </CardContent>
    </Card>
  );
};
