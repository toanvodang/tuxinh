import { ApiError, apiFetch } from "./client";
import type { BusinessInfo } from "./types";

/** Kiểu dữ liệu trang quản trị (mục 7). Khớp DTO bên API (TuXinh.Modules.*.Admin*). */

export type AdminRole = "admin" | "moderator" | "editor";

export const ROLE_LABELS: Record<AdminRole, string> = {
  admin: "Quản trị viên",
  moderator: "Kiểm duyệt viên",
  editor: "Biên tập nội dung",
};

export type TwoFactorStatus = {
  enabled: boolean;
  setupPending: boolean;
  adminRole: AdminRole | null;
  sessionVerified: boolean;
  verifiedUntil: string | null;
  recoveryCodesLeft: number;
};

export type TwoFactorSetup = { secret: string; otpauthUri: string; qrDataUrl: string };

export type AdminImage = { small: string; medium: string; large: string; width: number; height: number };

export type AdminSeller = {
  id: string;
  displayName: string;
  username: string;
  email: string | null;
  status: string;
  createdAt: string;
  emailVerified: boolean;
  phoneVerified: boolean;
  isFoundingSeller: boolean;
  listings: number;
  openReports: number;
};

export type ModerationItem = {
  seq: number;
  slug: string;
  title: string;
  description: string;
  price: number;
  isNegotiable: boolean;
  status: string;
  category: string;
  place: string;
  attributes: { name: string; value: string }[];
  images: AdminImage[];
  flags: string[];
  seller: AdminSeller;
  submittedAt: string;
  isEdit: boolean;
  youtubeId: string | null;
};

export type ModerationSummary = { pending: number; suspended: number; openReports: number; openReportTargets: number };

export type ReasonTemplate = { code: string; text: string };

export type ReasonTemplates = { reject: ReasonTemplate[]; report: { code: string; label: string }[] };

export type DecisionResult = { seq: number; ok: boolean; status: string | null; error: string | null };

export type AdminListingRow = {
  seq: number;
  slug: string;
  title: string;
  price: number;
  status: string;
  statusReason: string | null;
  holdReason: string | null;
  coverUrl: string | null;
  sellerId: string;
  sellerName: string;
  sellerUsername: string;
  createdAt: string;
  updatedAt: string;
  openReports: number;
};

export type Paged<T> = { items: T[]; total: number; page: number; pageSize: number };

export type ReportItem = {
  id: string;
  reason: string;
  reasonLabel: string;
  note: string | null;
  status: string;
  createdAt: string;
  reporterName: string;
  reporterUsername: string;
  resolvedAt: string | null;
  resolution: string | null;
  listingSeq: number | null;
  listingTitle: string | null;
};

export type AdminListingDetail = {
  listing: ModerationItem;
  statusReason: string | null;
  holdReason: string | null;
  createdAt: string;
  publishedAt: string | null;
  expiresAt: string | null;
  bumpedAt: string;
  views: number;
  favorites: number;
  contacts: number;
  bumps: number;
  versions: {
    version: number;
    action: string;
    at: string;
    changedBy: string;
    category: string | null;
    imageUrls: string[];
    snapshot: { title?: string; description?: string; price?: number; status?: string; isNegotiable?: boolean };
  }[];
  commitments: { commitmentVersion: string; contentVersion: number; at: string; ip: string | null; userAgent: string | null }[];
  reports: ReportItem[];
};

export type ReportGroup = {
  targetType: "listing" | "seller";
  listingSeq: number | null;
  listingSlug: string | null;
  listingTitle: string | null;
  listingStatus: string | null;
  coverUrl: string | null;
  seller: AdminSeller;
  count: number;
  reporters: number;
  reasons: Record<string, number>;
  firstAt: string;
  lastAt: string;
};

export type Keyword = { id: string; phrase: string; normalized: string; severity: "block" | "review"; note: string | null; createdAt: string };

export type HomePin = { seq: number; slug: string; title: string; status: string; coverUrl: string | null; sortOrder: number; pinnedUntil: string };

export type AdminUserRow = {
  id: string;
  displayName: string;
  username: string;
  email: string | null;
  phone: string | null;
  status: string;
  adminRole: AdminRole | null;
  emailVerified: boolean;
  phoneVerified: boolean;
  isFoundingSeller: boolean;
  twoFactorEnabled: boolean;
  createdAt: string;
  lockedUntil: string | null;
  lockReason: string | null;
};

export type AdminUserDetail = {
  user: AdminUserRow;
  avatarUrl: string | null;
  bio: string | null;
  provinceCode: string | null;
  lockedAt: string | null;
  activeSessions: number;
  lastSeenAt: string | null;
  logins: string[];
  recentAudit: { action: string; field: string | null; oldValue: string | null; newValue: string | null; at: string; ip: string | null; device: string | null }[];
};

export type PlatformSettings = {
  maxImages: number;
  maxImageMb: number;
  dailyLimit: { basic: number; phoneVerified: number };
  expireDays: number;
  bumpCooldownHours: number;
  bumpDailyPerUser: number;
  moderationMode: "auto" | "manual" | "hybrid";
  moderationRules: {
    bannedKeywords: boolean;
    newAccountFirstListings: number;
    contactInDescription: boolean;
    abnormalPrice: boolean;
    abnormalPriceFactor: number;
    reportedAccount: boolean;
  };
  rejectReasons: ReasonTemplate[];
  reportAutoHideThreshold: number;
  hotWeights: { view: number; favorite: number; contact: number };
  hotMaxPerSeller: number;
  contactRequireLogin: boolean;
  minVerificationToPost: "none" | "email" | "phone";
  /** "staff": chỉ tài khoản quản trị đăng tin (shop tự bán / ký gửi); "everyone": sàn rao vặt. */
  postingMode: "everyone" | "staff";
  /** Zalo của shop: SĐT 10 số hoặc https://zalo.me/... — nút "Nhắn Zalo" trên trang ký gửi. Rỗng = ẩn nút. */
  shopZalo: string;
  /** SĐT shop: nút Gọi trên mọi tin (chế độ chỉ shop). Rỗng = dùng Zalo của shop nếu là SĐT. */
  shopPhone: string;
  /** Địa chỉ cửa hàng: hiện ở chân trang kèm bản đồ Google. Rỗng = ẩn. */
  shopAddress: string;
  /** Giờ mở cửa, chữ tự do (vd "9:00 – 21:00, thứ 2 – chủ nhật"). Rỗng = ẩn. */
  shopHours: string;
  /** Thông tin hộ kinh doanh ở chân trang; để trống hết thì ẩn. */
  shopBusiness: BusinessInfo;
  /** Link trang Facebook / kênh TikTok của shop (chân trang). Rỗng = ẩn. */
  shopFacebook: string;
  shopTiktok: string;
  watermark: boolean;
  adminMfaHours: number;
  legalTermsVersion?: string;
  legalRulesVersion?: string;
  legalPrivacyVersion?: string;
  commitmentVersion?: string;
};

export type AuditRow = {
  id: number;
  at: string;
  actorId: string;
  actorName: string;
  actorUsername: string;
  action: string;
  targetType: string;
  targetId: string | null;
  before: unknown;
  after: unknown;
  reason: string | null;
  ip: string | null;
};

export type AdminCategory = {
  id: string;
  parentId: string | null;
  name: string;
  slug: string;
  level: number;
  sortOrder: number;
  isActive: boolean;
  isFeatured: boolean;
  attributes: { attributeId: string; code: string; name: string; isRequired: boolean; isFilterable: boolean; sortOrder: number }[];
};

export type AdminAttribute = {
  id: string;
  code: string;
  name: string;
  dataType: "SingleSelect" | "MultiSelect" | "Number" | "Text";
  unit: string | null;
  group: string | null;
  allowCustomValue: boolean;
  sortOrder: number;
  options: { value: string; label: string }[];
};

export type AdminProvince = { code: string; name: string; shortName: string | null; slug: string; wards: number };

export type AdminWard = { code: string; name: string; slug: string; latitude: number; longitude: number; manualOverride: boolean };

export type AdminPageRow = { id: string; slug: string; title: string; legalDocument: string | null; currentVersion: number; updatedAt: string };

export type AdminPageDetail = {
  page: AdminPageRow;
  versions: { version: number; title: string; body: string; changeNote: string | null; consentVersion: string | null; publishedAt: string }[];
};

export type AdminBanner = {
  id: string;
  title: string;
  imageKey: string;
  imageUrl: string;
  width: number;
  height: number;
  linkUrl: string | null;
  placement: string;
  startsAt: string | null;
  endsAt: string | null;
  sortOrder: number;
  isActive: boolean;
  state: "live" | "scheduled" | "ended" | "off";
};

export type AdminMenuItem = { location: "header" | "footer"; label: string; url: string; sortOrder: number; isActive: boolean };

export const LISTING_STATUS_LABELS: Record<string, string> = {
  Draft: "Nháp",
  Pending: "Chờ duyệt",
  Active: "Đang hiển thị",
  Sold: "Đã bán",
  Hidden: "Đã ẩn",
  Expired: "Hết hạn",
  Rejected: "Bị từ chối",
  Removed: "Bị gỡ",
  Deleted: "Người bán đã xoá",
  Suspended: "Tạm ẩn chờ xử lý",
};

export const HOLD_LABELS: Record<string, string> = {
  reports: "đủ ngưỡng báo cáo",
  seller_locked: "tài khoản người bán bị khoá",
};

/** "keyword:replica" → "Từ khoá: replica". */
export function flagLabel(flag: string): string {
  if (flag.startsWith("keyword:")) return `Từ khoá “${flag.slice(8)}”`;
  return (
    {
      manual: "Chế độ duyệt tay",
      new_account: "Tài khoản mới",
      contact_info: "SĐT / link trong mô tả",
      abnormal_price: "Giá bất thường",
      reported_account: "Tài khoản từng bị báo cáo",
    } as Record<string, string>
  )[flag] ?? flag;
}

/** Sự kiện: API báo phiên quản trị cần nhập lại mã 2FA (hết hạn) → khung quản trị hiện màn hình nhập mã. */
export const MFA_EVENT = "tx-admin-mfa";

/** apiFetch cho trang quản trị: gặp 403 mfa_required / mfa_setup_required thì báo khung quản trị. */
export async function adminFetch<T>(path: string, init?: Parameters<typeof apiFetch>[1]): Promise<T> {
  try {
    return await apiFetch<T>(path, init);
  } catch (e) {
    if (e instanceof ApiError && (e.problem.code === "mfa_required" || e.problem.code === "mfa_setup_required")) {
      window.dispatchEvent(new Event(MFA_EVENT));
    }
    throw e;
  }
}

export function errorText(e: unknown): string {
  if (e instanceof ApiError) {
    const first = e.problem.errors ? Object.values(e.problem.errors)[0]?.[0] : undefined;
    return first ?? e.problem.title;
  }
  return "Có lỗi xảy ra, vui lòng thử lại.";
}

export function dateTime(value: string | null | undefined): string {
  if (!value) return "—";
  return new Date(value).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit", year: "numeric" });
}

/** Giá trị cho <input type="datetime-local"> theo giờ máy người dùng. */
export function toLocalInput(value: string | null): string {
  if (!value) return "";
  const d = new Date(value);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export function fromLocalInput(value: string): string | null {
  return value ? new Date(value).toISOString() : null;
}

/** Dashboard thống kê (mục 7.5) — khớp StatsReport bên API (Listings/Application/StatsService.cs). */
export type StatsUnit = "day" | "week" | "month";

export type StatsRow = {
  period: string;
  newUsers: number;
  activeSellers: number;
  newListings: number;
  bumps: number;
  bumpSellers: number;
  views: number;
  favorites: number;
  contacts: number;
  reports: number;
  visibleListings: number;
  firstTimeSellers: number;
  returningSellers: number;
  sellersStillOpen: number;
  visits: number;
  visitors: number;
  newVisitors: number;
};

/** Lượt truy cập theo thứ (1 = thứ Hai … 7 = Chủ nhật) và giờ VN (0–23). Ô không có lượt nào thì không có trong mảng. */
export type StatsVisitCell = { weekday: number; hour: number; visits: number };

export type StatsTopItem = { key: string; name: string; newListings: number; views: number; contacts: number };
export type StatsTerm = { term: string; searches: number; zeroResults: number };

export type StatsReport = {
  unit: StatsUnit;
  from: string;
  to: string;
  generatedAt: string;
  pendingNow: number;
  rows: StatsRow[];
  totals: { activeSellers: number; bumpSellers: number; visibleListings: number };
  topCategories: StatsTopItem[];
  topProvinces: StatsTopItem[];
  topTerms: StatsTerm[];
  zeroResultTerms: StatsTerm[];
  visitsByHour: StatsVisitCell[];
};
