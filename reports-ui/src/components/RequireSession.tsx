import { Navigate, Outlet } from 'react-router-dom';
import { readSession } from '../lib/session';

/** Sends a visitor without a current token to the sign-in page. */
export default function RequireSession() {
  return readSession() ? <Outlet /> : <Navigate to="/login" replace />;
}
