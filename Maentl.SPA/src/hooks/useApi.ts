import axios from "axios";
import { useMsal } from "@azure/msal-react";
import { loginRequest } from "../authConfig";

export const useApi = () => {
  const { instance } = useMsal();

  const callProtectedApi = async (emailPayload: any) => {
    const account = instance.getAllAccounts()[0];
    if (!account) throw new Error("User not logged in");

    const result = await instance.acquireTokenSilent({
      ...loginRequest,
      account
    });

    const response = await axios.post("https://localhost:5001/api/emailactivity/process", emailPayload, {
      headers: {
        Authorization: `Bearer ${result.accessToken}`
      }
    });

    return response.data;
  };

  return { callProtectedApi };
};
