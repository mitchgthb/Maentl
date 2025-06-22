"use client"

import { useState, useEffect, useCallback } from "react"

export interface Document {
  id: string
  name: string
  type: string
  createdDate: string
  status: "active" | "archived" | "draft"
}

import { getDocuments } from "../services/api"

export const useDocuments = (userEmail: string) => {
  const [documents, setDocuments] = useState<Document[]>([])
  const [loading, setLoading] = useState<boolean>(true)
  const [error, setError] = useState<string | null>(null)

  const fetchDocuments = useCallback(async () => {
    try {
      setLoading(true)
      setError(null)
      const data = await getDocuments(userEmail)
      setDocuments(data)
    } catch (err) {
      setError(err instanceof Error ? err.message : "An error occurred")
      setDocuments([])
    } finally {
      setLoading(false)
    }
  }, [userEmail])

  useEffect(() => {
    fetchDocuments()
  }, [fetchDocuments])

  return {
    documents,
    loading,
    error,
    refetch: fetchDocuments,
  }
}
