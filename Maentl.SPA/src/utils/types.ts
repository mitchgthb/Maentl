export interface Document {
  id: string
  name: string
  type: string
  createdDate: string
  status: "active" | "archived" | "draft"
  size?: number
  author?: string
}

export interface Customer {
  id: string
  name: string
  email: string
  company: string
  status: "active" | "inactive" | "pending"
  phone?: string
  address?: string
  createdDate?: string
}

export interface Project {
  id: string
  name: string
  description: string
  startDate: string
  endDate?: string
  status: "planning" | "in-progress" | "completed" | "on-hold"
  budget?: number
  manager?: string
}

export interface WorkEntry {
  id: number;
  userEmail: string;
  sourceType: string;
  sourceReference: string;
  startTime: string;
  endTime: string;
  effortHours: number;
  effortMethod: string;
  workType: string;
  status: string;
  description: string;
  internalComment: string;
  isBillable: boolean;
  isApproved: boolean;
  approvedBy: string;
  approvedAt: string;
  projectId: number;
  customerId: string;
  wordCount?: number;
  estimatedEffortMinutes?: number;
}
