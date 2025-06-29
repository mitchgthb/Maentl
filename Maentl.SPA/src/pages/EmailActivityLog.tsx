import React, { useEffect, useState } from "react";
import { EmailActivityDto } from "../types/email";
import { getEmailActivities } from "../services/api";
import { Link } from "react-router-dom";
import { getAccount } from "../services/authService";

const getUserEmail = (): string | null => {
  return localStorage.getItem("userEmail");
};

// Set user email in localStorage if not already set
const ensureUserEmail = async (): Promise<string | null> => {
  let email = getUserEmail();
  
  // If email not in localStorage, try to get it from the account
  if (!email) {
    try {
      const account = await getAccount();
      if (account && account.username) {
        email = account.username;
        localStorage.setItem("userEmail", email);
        console.log("Set user email in localStorage:", email);
      }
    } catch (err) {
      console.error("Failed to get account info:", err);
    }
  }
  
  return email;
};

const formatWorkType = (type?: string) =>
  type?.replace(/([A-Z])/g, " $1").trim() ?? "-";

const EmailActivityLog: React.FC = () => {
  const [data, setData] = useState<EmailActivityDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [filter, setFilter] = useState<string>("");

  const [isFetching, setIsFetching] = useState(false);
  const [fetchStatus, setFetchStatus] = useState<string | null>(null);

  // Function to fetch emails from Graph API and process them
  const fetchAndProcessEmails = async () => {
    setIsFetching(true);
    setFetchStatus("Fetching emails from Outlook...");
    
    try {
      // First ensure we have a user email
      const email = await ensureUserEmail();
      
      if (!email) {
        setError("Please log in to fetch emails");
        return;
      }
      
      // Fetch emails from Graph API and process them
      const result = await getEmailActivities(true); // Pass true to fetch first
      
      // Update the data with the fetched emails
      setData(Array.isArray(result) ? result : []);
      setFetchStatus("Email fetch and processing completed!");
      
      console.log('Fetched and processed emails:', result);
    } catch (err: any) {
      console.error('Error fetching/processing emails:', err);
      setError(`Failed to fetch/process: ${err.message}`);
    } finally {
      setIsFetching(false);
    }
  };

  // Function to load saved email activities
  const fetchData = async () => {
    setLoading(true);
    setError(null);
    
    try {
      // First ensure we have a user email
      const email = await ensureUserEmail();
      
      if (!email) {
        setError("Please log in to view email activities");
        setData([]);
        return;
      }
      
      // Now fetch emails with the user email available
      const emails = await getEmailActivities(false); // Don't fetch new emails, just get saved ones
      
      // Ensure emails is an array before setting state
      setData(Array.isArray(emails) ? emails : []);
      
      // Log for debugging
      console.log('Loaded saved emails:', emails);
      console.log('Is array:', Array.isArray(emails));
    } catch (err: any) {
      console.error('Error loading saved emails:', err);
      setError(err.message || "Failed to load email activities.");
      // Reset data to empty array on error
      setData([]);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchData();
  }, []);

  // Ensure data is an array before filtering
  const safeData = Array.isArray(data) ? data : [];
  
  const filteredData = safeData.filter((d) =>
    d?.subject?.toLowerCase().includes(filter.toLowerCase()) ||
    d?.recipient?.toLowerCase().includes(filter.toLowerCase())
  );

  return (
    <div className="p-6 max-w-7xl mx-auto">
      <h1 className="text-2xl font-bold mb-4">Email Activity Log</h1>

      <div className="mb-4 flex flex-col gap-2">
        <div className="flex gap-2 items-center">
          <input
            type="text"
            className="border p-2 rounded w-full"
            placeholder="Search by subject or recipient..."
            value={filter}
            onChange={(e) => setFilter(e.target.value)}
          />
          <button
            onClick={fetchData}
            className="px-4 py-2 bg-blue-600 text-white rounded hover:bg-blue-700"
            disabled={isFetching}
          >
            Refresh
          </button>
          <button
            onClick={fetchAndProcessEmails}
            className="px-4 py-2 bg-green-600 text-white rounded hover:bg-green-700 flex items-center gap-2"
            disabled={isFetching}
          >
            {isFetching ? (
              <>
                <svg className="animate-spin h-4 w-4 text-white" xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24">
                  <circle className="opacity-25" cx="12" cy="12" r="10" stroke="currentColor" strokeWidth="4"></circle>
                  <path className="opacity-75" fill="currentColor" d="M4 12a8 8 0 018-8V0C5.373 0 0 5.373 0 12h4zm2 5.291A7.962 7.962 0 014 12H0c0 3.042 1.135 5.824 3 7.938l3-2.647z"></path>
                </svg>
                <span>Fetching...</span>
              </>
            ) : (
              "Fetch & Process New Emails"
            )}
          </button>
        </div>
        
        {fetchStatus && (
          <div className="mt-2 p-2 bg-blue-50 text-blue-700 border border-blue-100 rounded">
            {fetchStatus}
          </div>
        )}
      </div>

      {loading && <div>Loading...</div>}
      {error && <div className="text-red-600">{error}</div>}
      {!loading && !error && (
        <div className="overflow-x-auto max-h-[600px] border rounded">
          <table className="min-w-full divide-y divide-gray-200">
            <thead className="bg-gray-50 sticky top-0 z-10">
              <tr>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Subject</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">To</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Sent At</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Effort (min)</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Work Type</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Tags</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Parsing</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Attachments</th>
                <th className="px-4 py-2 text-left text-xs font-medium text-gray-500 uppercase">Linked WorkEntry</th>
              </tr>
            </thead>
            <tbody className="bg-white divide-y divide-gray-200">
              {filteredData.map((item) => (
                <tr key={item.messageId} className={item.isBillable ? "bg-green-50" : ""}>
                  <td className="px-4 py-2 font-medium">{item.subject}</td>
                  <td className="px-4 py-2">{item.recipient}</td>
                  <td className="px-4 py-2">{new Date(item.sentAt).toLocaleString()}</td>
                  <td className="px-4 py-2">{item.estimatedEffortMinutes ?? "-"}</td>
                  <td className="px-4 py-2">{formatWorkType(item.workType)}</td>
                  <td className="px-4 py-2">{item.tags ?? "-"}</td>
                  <td className="px-4 py-2">{item.parsingStrategy ?? "-"}</td>
                  <td className="px-4 py-2">
                    {item.attachments && item.attachments.length > 0 ? (
                      <ul>
                        {item.attachments.map((a, idx) => (
                          <li key={idx}>
                            {a.previewUrl ? (
                              <a
                                href={a.previewUrl}
                                target="_blank"
                                rel="noopener noreferrer"
                                className="text-blue-600 underline"
                              >
                                {a.fileName}
                              </a>
                            ) : (
                              a.fileName
                            )}
                          </li>
                        ))}
                      </ul>
                    ) : (
                      "-"
                    )}
                  </td>
                  <td className="px-4 py-2">
                    {item.workEntryId ? (
                      <Link to={`/workentry/${item.workEntryId}`} className="inline-block px-2 py-1 bg-blue-100 text-blue-700 rounded text-xs font-semibold">
                        Linked
                      </Link>
                    ) : (
                      <span className="inline-block px-2 py-1 bg-gray-100 text-gray-500 rounded text-xs">Unlinked</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <details className="mt-4">
        <summary className="cursor-pointer text-sm text-gray-500">Raw data</summary>
        <pre className="text-xs overflow-auto">{JSON.stringify(data, null, 2)}</pre>
      </details>
    </div>
  );
};

export default EmailActivityLog;
