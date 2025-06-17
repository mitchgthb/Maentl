"use client"

import type React from "react"
import { useState } from "react"
import { Navigate } from "react-router-dom"
import { useIsAuthenticated } from "@azure/msal-react"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Alert, AlertDescription } from "@/components/ui/alert"
import { Loader2, LogIn, Shield } from "lucide-react"
import LoginButton from "../components/LoginButton";
import { useMsal } from "@azure/msal-react";

const LoginView: React.FC = () => {
  const isAuthenticated = useIsAuthenticated();
  const { accounts, instance } = useMsal();
  const user = accounts[0];

  //Redirect if already authenticated
  if (isAuthenticated) {
    return <Navigate to="/documents" replace />;
  }

  return (
    <div className="min-h-screen flex items-center justify-center bg-gradient-to-br from-blue-50 to-indigo-100 p-4">
      <Card className="w-full max-w-md">
        <CardHeader className="text-center">
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-blue-100">
            <Shield className="h-6 w-6 text-blue-600" />
          </div>
          <CardTitle className="text-2xl font-bold">Welcome Back</CardTitle>
          <CardDescription>Sign in to your account using Microsoft authentication</CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          {/* Show user info if authenticated (for future use) */}
          {user && (
            <div className="text-center text-base text-blue-700">
              Signed in as: {user.name || user.username}
            </div>
          )}

          {/* Login button */}
          <LoginButton />

          {/* Placeholder for logout (future) */}
          {/* <Button onClick={handleLogout}>Logout</Button> */}

          <div className="text-center text-sm text-muted-foreground">
            <p>
              By signing in, you agree to our{" "}
              <a href="#" className="underline hover:text-primary">
                Terms of Service
              </a>{" "}
              and{" "}
              <a href="#" className="underline hover:text-primary">
                Privacy Policy
              </a>
            </p>
          </div>
        </CardContent>
      </Card>
    </div>
  );
};

export default LoginView
