export interface Email {
  id: number;
  subject: string;
  body: string;
  sender: string;
  recipients: string[];
  receivedAt: string;
  isRead: boolean;
  hasAttachments: boolean;
  importance: string;
  conversationId?: string;
  categories?: string[];
  folderPath: string;
  uniqueId: string;
  wordCount?: number;
}

export interface EmailAttachment {
  id: number;
  emailId: number;
  fileName: string;
  contentType: string;
  size: number;
  content?: string;
  isInline: boolean;
  contentId?: string;
}

export interface EmailActivity {
  id: number;
  subject: string;
  body: string;
  sender: string;
  receivedAt: string;
  userEmail: string;
  status: EmailActivityStatus;
  wordCount?: number;
  emailId?: number;
  workEntryId?: number;
}

export type EmailActivityStatus = 'new' | 'processed' | 'failed' | 'ignored';

export interface EmailFilters {
  folder?: string;
  searchQuery?: string;
  startDate?: Date;
  endDate?: Date;
  hasAttachments?: boolean;
  isRead?: boolean;
}

export interface EmailSortOptions {
  field: string;
  direction: 'asc' | 'desc';
}
