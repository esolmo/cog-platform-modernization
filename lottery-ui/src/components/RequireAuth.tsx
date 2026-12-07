import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { canManageResults, useAuthStore } from '../stores/authStore';

interface RequireAuthProps {
  /** Also require managing drawing results (Admin, LotteryManager, staff with Lottery.Manage). */
  resultManager?: boolean;
}

/** Renders the nested routes for a logged-in user; otherwise sends them to the login page. */
export function RequireAuth({ resultManager = false }: RequireAuthProps) {
  const location = useLocation();
  const accessToken = useAuthStore((s) => s.accessToken);
  const roles = useAuthStore((s) => s.roles);
  const userType = useAuthStore((s) => s.userType);
  const permissions = useAuthStore((s) => s.permissions);

  if (!accessToken) return <Navigate to="/login" replace state={{ from: location.pathname }} />;
  if (resultManager && !canManageResults(roles, userType, permissions)) return <Navigate to="/games" replace />;
  return <Outlet />;
}
