import React from "react";

interface Props {
  result?: {
    message: string;
    emailId: string;
    workEntryId: string;
    effortHours: number;
    workType: string;
    complexityScore: number;
  };
  error?: string;
}

const WorkEntryFeedback: React.FC<Props> = ({ result, error }) => {
  if (error) {
    return (
      <div className="mt-4 p-4 bg-red-100 text-red-700 rounded">{error}</div>
    );
  }
  if (!result) return null;
  return (
    <div className="mt-4 p-4 bg-green-100 text-green-800 rounded">
      <div>{result.message}</div>
      <div className="mt-2 text-sm">
        <div>Work Entry ID: <b>{result.workEntryId}</b></div>
        <div>Effort: <b>{result.effortHours}h</b></div>
        <div>Type: <b>{result.workType}</b></div>
        <div>Complexity: <b>{result.complexityScore}</b></div>
      </div>
    </div>
  );
};

export default WorkEntryFeedback;
