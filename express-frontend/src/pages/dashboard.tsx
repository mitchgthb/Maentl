import { useAuth } from "../auth/AuthContext";
import { useEffect, useState } from "react";

export default function Dashboard() {
  const { user } = useAuth(); // here
  const [users, setUsers] = useState<any[]>([]);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!user) return; // Don’t fetch unless logged in

    fetch("/api/users", {
      headers: {
        Authorization: "Bearer mock-token",
      },
    })
      .then(res => {
        if (!res.ok) throw new Error(`Error ${res.status}`);
        return res.json();
      })
      .then(data => setUsers(data))
      .catch(err => setError(err.message));
  }, [user]);

  if (!user) return <p className="p-4">Please log in to view this page.</p>;

  return (
    <div className="p-4">
      <h2 className="text-xl font-bold mb-2">Welcome, {user}</h2>
      <h3 className="text-lg font-semibold">User List:</h3>
      {error ? (
        <p className="text-red-500">Error: {error}</p>
      ) : (
        <ul className="list-disc pl-5">
          {users.map((u) => (
            <li key={u.id}>
              {u.displayName} — {u.email}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
