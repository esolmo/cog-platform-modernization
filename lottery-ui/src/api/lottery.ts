import axios from 'axios';

const api = axios.create({ baseURL: '/api' });

api.interceptors.request.use((config) => {
  const token = localStorage.getItem('accessToken');
  if (token) config.headers.Authorization = `Bearer ${token}`;
  return config;
});

export interface LotteryGame {
  id: number;
  name: string;
  gameType: 'Pick3' | 'Pick4';
  isActive: boolean;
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
  getGames: () => api.get<LotteryGame[]>('/lottery/games').then((r) => r.data),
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
