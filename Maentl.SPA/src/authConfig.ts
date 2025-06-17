import { Configuration } from "@azure/msal-browser";

export const msalConfig: Configuration = {
  auth: {
    clientId: "0330a3bc-7414-4474-afed-37b566cf2cb8",
    authority: "https://login.microsoftonline.com/05206c19-ed8a-457e-8570-46ea07869328",
    redirectUri: "http://localhost:5173"
  },
  cache: {
    cacheLocation: "sessionStorage",
    storeAuthStateInCookie: false
  }
};

export const loginRequest = {
  scopes: ["api://0330a3bc-7414-4474-afed-37b566cf2cb8/Employees.Read.All"],
  prompt: "login"
};
