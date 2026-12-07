import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import GamesPage from './pages/GamesPage';
import PickPage from './pages/PickPage';
import HistoryPage from './pages/HistoryPage';
import TicketDetailPage from './pages/TicketDetailPage';
import LoginPage from './pages/LoginPage';
import ResultsPage from './pages/ResultsPage';
import PrizesPage from './pages/PrizesPage';
import { RequireAuth } from './components/RequireAuth';

export default function App() {
  return (
    <BrowserRouter>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route element={<RequireAuth />}>
          <Route path="/" element={<Navigate to="/games" replace />} />
          <Route path="/games" element={<GamesPage />} />
          <Route path="/games/:gameId/pick" element={<PickPage />} />
          <Route path="/history" element={<HistoryPage />} />
          <Route path="/tickets/:id" element={<TicketDetailPage />} />
          <Route element={<RequireAuth resultManager />}>
            <Route path="/results" element={<ResultsPage />} />
            <Route path="/prizes" element={<PrizesPage />} />
          </Route>
        </Route>
        <Route path="*" element={<Navigate to="/games" replace />} />
      </Routes>
    </BrowserRouter>
  );
}
