import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { canManageResults, useAuthStore } from '../stores/authStore';

interface RequireAuthProps {
  /** Also require a role that manages drawing results (Admin, LotteryManager). */
  resultManager?: boolean;
}

/** Renders the nested routes for a logged-in user; otherwise sends them to the login page. */
export function RequireAuth({ resultManager = false }: RequireAuthProps) {
  const location = useLocation();
  const accessToken = useAuthStore((s) => s.accessToken);
  const roles = useAuthStore((s) => s.roles);

  if (!accessToken) return <Navigate to="/login" replace state={{ from: location.pathname }} />;
  if (resultManager && !canManageResults(roles)) return <Navigate to="/games" replace />;
  return <Outlet />;
}
