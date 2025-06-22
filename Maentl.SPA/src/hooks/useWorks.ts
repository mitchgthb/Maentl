"use client"

import { useState, useEffect, useCallback } from "react"
import { getWorks } from "../services/api"

export interface Work {
  id: string
  title: string
  assignee: string
  dueDate: string
  priority: "low" | "medium" | "high" | "urgent"
  status: "todo" | "in-progress" | "review" | "completed"
}

export const useWorks = (userEmail: string) => {
  const [works, setWorks] = useState<Work[]>([])
  const [loading, setLoading] = useState<boolean>(true)
  const [error, setError] = useState<string | null>(null)

  const fetchWorks = useCallback(async () => {
    try {
      setLoading(true)
      setError(null)
      const data = await getWorks(userEmail)
      setWorks(data)
    } catch (err) {
      setError(err instanceof Error ? err.message : "An error occurred")
      setWorks([])
    } finally {
      setLoading(false)
    }
  }, [userEmail])

  useEffect(() => {
    fetchWorks()
  }, [fetchWorks])

  return {
    works,
    loading,
    error,
    refetch: fetchWorks,
  }
}
