import { PublicClientApplication, type Configuration } from "@azure/msal-browser"

const msalConfig: Configuration = {
  auth: {
    // SPA registration client ID from .env
    clientId: import.meta.env.VITE_AZURE_CLIENT_ID || "",
    authority: `https://login.microsoftonline.com/${import.meta.env.VITE_AZURE_TENANT_ID || "common"}`,
    redirectUri: window.location.origin,
  },
  cache: {
    cacheLocation: "sessionStorage",
    storeAuthStateInCookie: false,
  },
};

export const API_SCOPE = import.meta.env.VITE_API_SCOPE || ""; // e.g. api://<api-client-id>/access_mails

export const pca = new PublicClientApplication(msalConfig);
