// Types
export * from './types/email.types';

// Services
export { emailService, EmailService } from './services/emailService';

// Hooks
export { useEmails } from './hooks/useEmails';
export type { UseEmailsReturn } from './hooks/useEmails';
export { useEmailActivities } from './hooks/useEmailActivities';
export type { UseEmailActivitiesReturn } from './hooks/useEmailActivities';

// Components
export { EmailListItem } from './components/EmailListItem';
export { EmailFilters } from './components/EmailFilters';
export { EmailViewer } from './components/EmailViewer';
export { EmailActivityItem } from './components/EmailActivityItem';
export { EmailSyncManager } from './components/EmailSyncManager';
export { EmailContainer } from './components/EmailContainer';
