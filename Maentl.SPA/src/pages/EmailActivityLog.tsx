import React, { useEffect, useState } from "react";
import { EmailActivityDto } from "../types/email";
import { getEmailActivities } from "../services/api";
import { Link } from "react-router-dom";

const getUserEmail = (): string | null => {
  return localStorage.getItem("userEmail");
};

const formatWorkType = (type?: string) =>
  type?.replace(/([A-Z])/g, " $1").trim() ?? "-";

const EmailActivityLog: React.FC = () => {
  const [data, setData] = useState<EmailActivityDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [filter, setFilter] = useState<string>("");

  const fetchData = async () => {
    setLoading(true);
    setError(null);
    try {
      const emails = await getEmailActivities();
      setData(emails);
    } catch (err: any) {
      setError(err.message || "Failed to fetch email activities.");
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchData();
  }, []);

  const filteredData = data.filter((d) =>
    d.subject?.toLowerCase().includes(filter.toLowerCase()) ||
    d.recipient?.toLowerCase().includes(filter.toLowerCase())
  );

  return (
    <div className="p-6 max-w-7xl mx-auto">
      <h1 className="text-2xl font-bold mb-4">Email Activity Log</h1>

      <div className="mb-4 flex gap-2 items-center">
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
        >
          Refresh
        </button>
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
