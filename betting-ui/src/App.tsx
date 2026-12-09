'use strict'

import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import { useAuthStore } from '@/stores/authStore'
import { MainLayout } from '@/components/layout/MainLayout'
import { PlayerLayout } from '@/components/layout/PlayerLayout'
import { LoginPage } from '@/pages/LoginPage'
import { SportSelectionPage } from '@/pages/SportSelectionPage'
import { GameSelectionPage } from '@/pages/GameSelectionPage'
import { WagerEntryPage } from '@/pages/WagerEntryPage'
import { WagerConfirmationPage } from '@/pages/WagerConfirmationPage'
import { PendingWagersPage } from '@/pages/PendingWagersPage'
import { MyBetsPage } from '@/pages/MyBetsPage'
import { AccountPage } from '@/pages/AccountPage'
import { ActivityPage } from '@/pages/ActivityPage'
import { GamesManagerPage } from '@/pages/admin/GamesManagerPage'
import { GameDetailPage } from '@/pages/admin/GameDetailPage'
import { SportsManagerPage } from '@/pages/admin/SportsManagerPage'
import { ShadesPage } from '@/pages/ShadesPage'

function RequireAuth({ children }: { children: React.ReactNode }): React.ReactElement {
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated)
  return isAuthenticated ? <>{children}</> : <Navigate to="/login" replace />
}

/** A player (customer login) gets the sportsbook; staff and agents the back-office layout. */
function AppLayout(): React.ReactElement {
  const isPlayer = useAuthStore((s) => s.customerId !== null)
  return isPlayer ? <PlayerLayout /> : <MainLayout />
}

export default function App(): React.ReactElement {
  return (
    <BrowserRouter>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route
          element={
            <RequireAuth>
              <AppLayout />
            </RequireAuth>
          }
        >
          <Route index element={<Navigate to="/sports" replace />} />
          <Route path="/sports" element={<SportSelectionPage />} />
          <Route path="/sports/:sportId/games" element={<GameSelectionPage />} />
          <Route path="/wager/new" element={<WagerEntryPage />} />
          <Route path="/wager/confirm" element={<WagerConfirmationPage />} />
          <Route path="/wagers/pending" element={<PendingWagersPage />} />
          <Route path="/bets" element={<MyBetsPage />} />
          <Route path="/account" element={<AccountPage />} />
          <Route path="/account/activity" element={<ActivityPage />} />
          <Route path="/shades" element={<ShadesPage />} />
          <Route path="/admin/games" element={<GamesManagerPage />} />
          <Route path="/admin/games/:gameId" element={<GameDetailPage />} />
          <Route path="/admin/sports" element={<SportsManagerPage />} />
        </Route>
      </Routes>
    </BrowserRouter>
  )
}
