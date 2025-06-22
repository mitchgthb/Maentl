import React, { useState, useEffect } from "react";
import { sendEmail, EmailSendRequest, EmailSendResponse } from "../api/EmailAPI";
import WorkEntryFeedback from "../components/WorkEntryFeedback";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Textarea } from "@/components/ui/textarea";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";

interface Project {
  id: string;
  name: string;
}

const SendEmailPage: React.FC = () => {
  const [to, setTo] = useState("");
  const [subject, setSubject] = useState("");
  const [body, setBody] = useState("");
  const [projectId, setProjectId] = useState<string | undefined>(undefined);
  const [projects, setProjects] = useState<Project[]>([]);
  const [loading, setLoading] = useState(false);
  const [result, setResult] = useState<EmailSendResponse | undefined>();
  const [error, setError] = useState<string | undefined>();

  useEffect(() => {
    // Fetch projects for dropdown
    fetch("/api/projects")
      .then((res) => res.json())
      .then((data) => setProjects(data))
      .catch(() => setProjects([]));
  }, []);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError(undefined);
    setResult(undefined);
    try {
      const data: EmailSendRequest = { to, subject, body };
      if (projectId) data.projectId = projectId;
      const response = await sendEmail(data);
      setResult(response);
    } catch (err: any) {
      setError(err.message || "Failed to send email");
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="container mx-auto p-6 max-w-xl">
      <Card>
        <CardHeader>
          <CardTitle>Send Email &amp; Log Work</CardTitle>
        </CardHeader>
        <CardContent>
          <form onSubmit={handleSubmit} className="space-y-4">
            <Input
              type="email"
              placeholder="To"
              value={to}
              onChange={(e) => setTo(e.target.value)}
              required
            />
            <Input
              type="text"
              placeholder="Subject"
              value={subject}
              onChange={(e) => setSubject(e.target.value)}
              required
            />
            <Textarea
              placeholder="Body"
              rows={6}
              value={body}
              onChange={(e) => setBody(e.target.value)}
              required
            />
            <select
              className="w-full border rounded p-2"
              value={projectId || ""}
              onChange={(e) => setProjectId(e.target.value || undefined)}
            >
              <option value="">No Project</option>
              {projects.map((p) => (
                <option key={p.id} value={p.id}>{p.name}</option>
              ))}
            </select>
            <Button type="submit" disabled={loading} className="w-full">
              {loading ? "Sending..." : "Send Email"}
            </Button>
          </form>
          <WorkEntryFeedback result={result} error={error} />
        </CardContent>
      </Card>
    </div>
  );
};

export default SendEmailPage;
