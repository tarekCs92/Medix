import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import {
  getAccessToken,
  getGetMeQueryKey,
  login as loginRequest,
  onUnauthorized,
  setAccessToken,
  useGetMe,
  type LoginRequest,
  type UserProfile,
} from '@medix/api-client';

interface AuthState {
  user: UserProfile | null;
  /** True while the saved token is being checked on startup. */
  loading: boolean;
  signIn: (request: LoginRequest) => Promise<UserProfile>;
  signOut: () => void;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [hasToken, setHasToken] = useState(() => getAccessToken() !== null);

  const me = useGetMe({ query: { enabled: hasToken, retry: false } });
  const user = hasToken && me.data?.status === 200 ? me.data.data : null;

  const signOut = useCallback(() => {
    setAccessToken(null);
    setHasToken(false);
    queryClient.clear();
  }, [queryClient]);

  // Expired or revoked token anywhere in the app => back to login.
  useEffect(() => onUnauthorized(signOut), [signOut]);

  const signIn = useCallback(
    async (request: LoginRequest) => {
      const response = await loginRequest(request);
      if (response.status !== 200) {
        throw new Error('Unexpected login response');
      }
      setAccessToken(response.data.accessToken);
      queryClient.setQueryData(getGetMeQueryKey(), { data: response.data.user, status: 200, headers: new Headers() });
      setHasToken(true);
      return response.data.user;
    },
    [queryClient],
  );

  const value = useMemo<AuthState>(
    () => ({ user, loading: hasToken && me.isPending, signIn, signOut }),
    [user, hasToken, me.isPending, signIn, signOut],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const context = useContext(AuthContext);
  if (!context) {
    throw new Error('useAuth must be used inside AuthProvider');
  }
  return context;
}
