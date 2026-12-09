import { NavLink, Outlet, useNavigate } from 'react-router-dom';
import { useAuthStore } from '../stores/authStore';
import { useAccountsAccess } from '../lib/useAccountsAccess';
import type { AccountsAccess } from '../lib/access';

const navLinks: { to: string; label: string; visible: (access: AccountsAccess) => boolean }[] = [
  { to: '/customers',           label: 'Customers',          visible: () => true },
  { to: '/agents',              label: 'Agents',             visible: (a) => a.canSeeAgents },
  { to: '/settlement',          label: 'Settlement',         visible: (a) => a.canSeeAgents },
  { to: '/position',            label: 'Position',           visible: (a) => a.canSeeAgents },
  { to: '/reports/weekly-figures', label: 'Weekly Figures',  visible: (a) => a.canSeeAgents },
  { to: '/reports/position-by-game', label: 'Position by Game', visible: (a) => a.canSeeAgents },
  { to: '/reports/customer-transactions', label: 'Customer Transactions', visible: (a) => a.canSeeAgents },
  { to: '/reports/ip-checker', label: 'IP Checker', visible: (a) => a.canSeeAgents },
  { to: '/transactions/batch',  label: 'Batch Transactions', visible: (a) => a.canPostTransactions },
];

export default function Layout() {
  const { loginName, clearAuth } = useAuthStore();
  const access = useAccountsAccess();
  const navigate = useNavigate();

  const handleLogout = () => {
    clearAuth();
    navigate('/login');
  };

  return (
    <div className="flex h-screen bg-gray-100">
      {/* Sidebar */}
      <aside className="w-64 bg-gray-900 text-white flex flex-col">
        <div className="px-6 py-5 border-b border-gray-700">
          <h1 className="text-xl font-bold tracking-wide">COG Accounts</h1>
          {loginName && (
            <p className="text-xs text-gray-400 mt-1">{loginName}</p>
          )}
        </div>
        <nav className="flex-1 px-4 py-4 space-y-1">
          {navLinks.filter(({ visible }) => visible(access)).map(({ to, label }) => (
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
            onClick={handleLogout}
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
