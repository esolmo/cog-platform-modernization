import { Link, useNavigate } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { canManageResults, useAuthStore } from '../stores/authStore';

/** Header links: My Tickets, Results and Prizes (lottery managers only), the login name and Log out. */
export function AccountMenu() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { loginName, roles, userType, permissions, logout } = useAuthStore();

  const onLogout = () => {
    logout();
    queryClient.clear();
    navigate('/login', { replace: true });
  };

  return (
    <nav className="flex items-center gap-4 text-sm">
      <Link to="/history" className="text-indigo-200 hover:text-white">My Tickets</Link>
      {canManageResults(roles, userType, permissions) && (
        <>
          <Link to="/results" className="text-indigo-200 hover:text-white">Results</Link>
          <Link to="/prizes" className="text-indigo-200 hover:text-white">Prizes</Link>
        </>
      )}
      {loginName && <span className="text-indigo-300">{loginName}</span>}
      <button type="button" onClick={onLogout} className="text-indigo-200 hover:text-white">Log out</button>
    </nav>
  );
}
