import axios, { type AxiosError, type InternalAxiosRequestConfig } from 'axios';
import { useAuthStore } from '../stores/authStore';

const api = axios.create({ baseURL: '/api' });

api.interceptors.request.use((config) => {
  const token = useAuthStore.getState().accessToken;
  if (token) config.headers.Authorization = `Bearer ${token}`;
  return config;
});

// One refresh at a time: auth-service rotates refresh tokens and treats a reused one as stolen,
// so requests that fail together must wait for the same refresh instead of each sending one.
let refreshInFlight: Promise<string> | null = null;

export function refreshAccessToken(refreshToken: string): Promise<string> {
  refreshInFlight ??= axios
    .post<{ accessToken: string; refreshToken: string }>('/api/auth/refresh', { refreshToken })
    .then(({ data }) => {
      useAuthStore.getState().setTokens(data.accessToken, data.refreshToken);
      return data.accessToken;
    })
    .finally(() => {
      refreshInFlight = null;
    });
  return refreshInFlight;
}

// An expired access token is refreshed once; if that fails the user logs in again.
api.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const original = error.config as (InternalAxiosRequestConfig & { _retry?: boolean }) | undefined;
    const { refreshToken, logout } = useAuthStore.getState();
    if (error.response?.status === 401 && original && !original._retry && refreshToken) {
      original._retry = true;
      try {
        original.headers.Authorization = `Bearer ${await refreshAccessToken(refreshToken)}`;
        return api(original);
      } catch {
        logout();
      }
    } else if (error.response?.status === 401) {
      logout();
    }
    return Promise.reject(error);
  },
);

export interface LoginResponse {
  accessToken: string;
  refreshToken: string;
  loginName: string;
  roles: string[];
  userType?: string;
  permissions?: string[];
}

/** A drawing that has taken place: its result, if posted, and how many tickets are still pending. */
export interface DrawingResult {
  id: number;
  gameName: string;
  gameType: 'Pick3' | 'Pick4';
  name: string;
  drawingDate: string;
  winningNumbers: string | null;
  resultPostedAt: string | null;
  resultPostedBy: string | null;
  ticketCount: number;
  /** Tickets not graded yet, or not yet re-graded after a correction. */
  pendingTicketCount: number;
  /** 0 before a result, 1 once posted, +1 per correction. */
  resultVersion: number;
  corrections: ResultCorrection[];
}

export interface ResultCorrection {
  resultVersion: number;
  previousNumbers: string;
  newNumbers: string;
  reason: string;
  correctedBy: string;
  correctedAt: string;
}

export interface GradingSummary {
  drawingId: number;
  winningNumbers: string;
  ticketsGraded: number;
  winners: number;
  totalPaid: number;
  ticketsAwaitingPayout: number;
  resultVersion: number;
  /** Graded tickets whose status or payout a correction changed. */
  ticketsRegraded: number;
  /** Credited minus taken back by those changes. */
  netAdjustment: number;
  /** Tickets whose change the ledger refused; they keep their earlier grading until graded again. */
  ticketsAwaitingAdjustment: number;
  /** Tickets past the request's limit; lottery-service's background worker grades them. */
  ticketsRemaining: number;
}

export interface LotteryGame {
  id: number;
  name: string;
  gameType: 'Pick3' | 'Pick4';
  isActive: boolean;
  /** Prize per unit staked on a straight pick. */
  straightPrizeMultiplier: number;
  /** Prize per unit of each boxed permutation's share of the stake. */
  boxedPrizeMultiplier: number;
}

/** A game's prizes as Admin and lottery managers see them. */
export interface GamePrizes extends LotteryGame {
  prizesUpdatedAt: string | null;
  prizesUpdatedBy: string | null;
}

export interface DrawingDetail {
  id: number;
  lotteryGameId: number;
  gameName: string;
  name: string;
  drawingDate: string;
  timeZoneId: string;
  minutesToDraw: number;
}

export interface PickRequest {
  number1: number;
  number2: number;
  number3: number;
  number4: number;
  amount: number;
}

export interface PurchaseRequest {
  drawingDetailId: number;
  dateToPlay: string;
  pickType: 1 | 2; // 1=Straight, 2=Boxed
  picks: PickRequest[];
}

export interface PickEntryDto {
  number1: number;
  number2: number;
  number3: number;
  number4: number;
  pickType: 'Straight' | 'Boxed';
  playCount: number;
  amount: number;
  cost: number;
  prize: number;
}

/** Pending until the drawing's result is posted (and, for a winner, its payout credited). */
export type TicketStatus = 'Pending' | 'Won' | 'Lost';

export interface TicketDto {
  id: number;
  drawingDetailId: number;
  drawingName: string;
  dateToPlay: string;
  eventDate: string;
  total: number;
  description: string;
  purchasedAt: string;
  picks: PickEntryDto[];
  status: TicketStatus;
  /** Amount credited: 0 when lost, null while pending. */
  payout: number | null;
  gradedAt: string | null;
  /** The drawn digits in order ("123" / "1234"), once posted. */
  winningNumbers: string | null;
  gameType: LotteryGame['gameType'];
}

export const lotteryApi = {
  login: (loginName: string, password: string) =>
    api.post<LoginResponse>('/auth/login', { loginName, password }).then((r) => r.data),
  getRecentResults: (days = 7) =>
    api.get<DrawingResult[]>('/lottery/drawings/results', { params: { days } }).then((r) => r.data),
  postResult: (drawingId: number, winningNumbers: string) =>
    api.put<GradingSummary>(`/lottery/drawings/${drawingId}/result`, { winningNumbers }).then((r) => r.data),
  correctResult: (drawingId: number, winningNumbers: string, reason: string) =>
    api.put<GradingSummary>(`/lottery/drawings/${drawingId}/result/correction`, { winningNumbers, reason }).then((r) => r.data),
  gradeDrawing: (drawingId: number) =>
    api.post<GradingSummary>(`/lottery/drawings/${drawingId}/grade`).then((r) => r.data),
  getGames: () => api.get<LotteryGame[]>('/lottery/games').then((r) => r.data),
  getPrizes: () => api.get<GamePrizes[]>('/lottery/games/prizes').then((r) => r.data),
  updatePrizes: (gameId: number, straightPrizeMultiplier: number, boxedPrizeMultiplier: number) =>
    api
      .put<GamePrizes>(`/lottery/games/${gameId}/prizes`, { straightPrizeMultiplier, boxedPrizeMultiplier })
      .then((r) => r.data),
  getDrawings: (gameId: number) =>
    api.get<DrawingDetail[]>(`/lottery/games/${gameId}/drawings`).then((r) => r.data),
  previewPicks: (request: PurchaseRequest) =>
    api.post<PickEntryDto[]>('/lottery/tickets/preview', request).then((r) => r.data),
  purchaseTicket: (request: PurchaseRequest) =>
    api.post<TicketDto>('/lottery/tickets', request).then((r) => r.data),
  getMyTickets: (from?: string, to?: string) =>
    api
      .get<TicketDto[]>('/lottery/tickets/my', { params: { from, to } })
      .then((r) => r.data),
  getTicket: (id: number) =>
    api.get<TicketDto>(`/lottery/tickets/${id}`).then((r) => r.data),
};
