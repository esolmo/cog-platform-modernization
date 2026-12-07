import { NavLink, Outlet, useNavigate } from 'react-router-dom';
import { clearSession, readSession } from '../lib/session';

const navLinks = [
  { to: '/wagers',       label: 'Wager Activity' },
  { to: '/transactions', label: 'Changed Transactions' },
  { to: '/agents',       label: 'Agents & Customers' },
];

export default function DashboardLayout() {
  const navigate = useNavigate();
  const session = readSession();

  const signOut = () => {
    clearSession();
    navigate('/login', { replace: true });
  };

  return (
    <div className="flex h-screen bg-gray-100">
      {/* Sidebar */}
      <aside className="w-64 bg-gray-900 text-white flex flex-col">
        <div className="px-6 py-5 border-b border-gray-700">
          <h1 className="text-xl font-bold tracking-wide">COG Reports</h1>
          {session && (
            <p className="text-xs text-gray-400 mt-1" data-testid="signed-in-as">
              {session.loginName}
              {session.userType === 'Agent' && session.domainId !== null ? ` · agent #${session.domainId}` : ''}
            </p>
          )}
        </div>
        <nav className="flex-1 px-4 py-4 space-y-1">
          {navLinks.map(({ to, label }) => (
            <NavLink
              key={to}
              to={to}
              className={({ isActive }) =>
                `block px-4 py-2 rounded-md text-sm font-medium transition-colors ${
                  isActive
                    ? 'bg-indigo-600 text-white'
                    : 'text-gray-300 hover:bg-gray-700 hover:text-white'
                }`
              }
            >
              {label}
            </NavLink>
          ))}
        </nav>
        <div className="px-4 py-4 border-t border-gray-700">
          <button
            type="button"
            onClick={signOut}
            className="w-full px-4 py-2 text-sm text-gray-300 hover:text-white hover:bg-gray-700 rounded-md text-left"
          >
            Sign out
          </button>
        </div>
      </aside>

      {/* Main content */}
      <main className="flex-1 overflow-auto">
        <div className="p-8">
          <Outlet />
        </div>
      </main>
    </div>
  );
}
