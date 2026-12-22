// Kiểu dữ liệu khớp với API /api/v1 (TuXinh.Modules.*.Contracts).

export type ListingCard = {
  seq: number;
  slug: string;
  title: string;
  price: number;
  isNegotiable: boolean;
  size: string | null;
  condition: string | null;
  conditionCode: string | null;
  provinceName: string;
  wardName: string | null;
  distanceKm: number | null;
  bumpedAt: string;
  coverUrl: string | null;
  status: string;
  /** Để ẩn tin của người đã bị chặn (mục 6.6) ngay trên trình duyệt — trang dùng chung cache. */
  sellerId: string;
};

export type CursorPage<T> = { items: T[]; nextCursor: string | null };

/** GET /listings. fuzzy: tìm đúng từ khoá không ra tin → đang hiện kết quả gần đúng (chịu lỗi gõ, chỉ 1 trang). */
export type ListingSearchPage = CursorPage<ListingCard> & { fuzzy: boolean };

/** GET /listings/count: "Xem N tin" trước khi áp dụng bộ lọc. */
export type ListingCount = { count: number; capped: boolean; fuzzy: boolean };

/** GET /search/suggest. category: mở thẳng danh mục; term: tìm từ khoá. */
export type SearchSuggestion = { text: string; kind: "category" | "term"; url: string | null };

/** Tìm kiếm đã lưu (mục 3.5). */
export type SavedSearch = {
  id: number;
  name: string;
  url: string;
  apiQuery: string;
  notify: boolean;
  createdAt: string;
  lastNotifiedAt: string | null;
};

export type CategoryTreeNode = {
  name: string;
  slug: string;
  isFeatured: boolean;
  children: CategoryTreeNode[];
};

export type CategoryDto = {
  id: string;
  name: string;
  slug: string;
  parentId: string | null;
  level: number;
  sortOrder: number;
  isFeatured: boolean;
};

export type AttributeOption = { value: string; label: string };

export type AttributeDto = {
  code: string;
  name: string;
  dataType: "SingleSelect" | "MultiSelect" | "Number" | "Text";
  unit: string | null;
  group: string | null;
  allowCustomValue: boolean;
  isRequired: boolean;
  isFilterable: boolean;
  sortOrder: number;
  options: AttributeOption[];
};

export type CategoryDetail = {
  category: CategoryDto;
  breadcrumb: CategoryDto[];
  children: CategoryDto[];
  attributes: AttributeDto[];
};

export type Province = { code: string; name: string; shortName: string; slug: string };

export type HomeFeed = {
  hot: ListingCard[];
  recent: ListingCard[];
  categories: CategoryTreeNode[];
};

export type ImageUrls = { small: string; medium: string; large: string; width: number; height: number };

export type ListingAttributeValue = {
  code: string;
  name: string;
  group: string | null;
  unit: string | null;
  values: string[];
};

export type SellerBlock = {
  displayName: string;
  username: string;
  avatarUrl: string | null;
  phoneVerified: boolean;
  isFoundingSeller: boolean;
  joinedAt: string;
  activeListings: number;
  soldListings: number;
};

export type ListingDetail = {
  seq: number;
  slug: string;
  title: string;
  description: string;
  price: number;
  isNegotiable: boolean;
  /** meetup / cod / prepaid; rỗng = tin cũ chưa khai báo. */
  delivery: string[];
  /** buyer / seller / negotiable; null khi không ship. */
  shippingFee: string | null;
  status: "Active" | "Sold" | "Expired" | string;
  breadcrumb: CategoryDto[];
  attributes: ListingAttributeValue[];
  provinceName: string;
  wardName: string | null;
  images: ImageUrls[];
  youtubeId: string | null;
  publishedAt: string | null;
  bumpedAt: string;
  favoriteCount: number;
  seller: SellerBlock;
  buyerWarningLevel: "strong" | "normal";
  similar: ListingCard[];
};

/** Trang người bán /shop/{username}. Không có SĐT/email. */
export type SellerProfile = {
  displayName: string;
  username: string;
  avatarUrl: string | null;
  bio: string | null;
  provinceName: string | null;
  phoneVerified: boolean;
  isFoundingSeller: boolean;
  joinedAt: string;
  activeListings: number;
  soldListings: number;
  buyerWarningLevel: "strong" | "normal";
};

// ---- Tài khoản (chỉ dùng phía trình duyệt, không bao giờ cache) ----

export type LinkedLogin = { provider: string; name: string | null; linkedAt: string };

export type EmailPrefs = { followedSeller: boolean; favoriteChange: boolean; savedSearch: boolean; listingStatus: boolean };

export type PendingConsent = { document: "terms" | "rules" | "privacy"; version: string };

export type Me = {
  id: string;
  email: string | null;
  emailVerified: boolean;
  displayName: string;
  username: string;
  avatarUrl: string | null;
  bio: string | null;
  phone: string | null;
  phoneVerified: boolean;
  showPhone: boolean;
  zaloUrl: string | null;
  provinceCode: string | null;
  hasPassword: boolean;
  logins: LinkedLogin[];
  emailPrefs: EmailPrefs;
  pendingConsents: PendingConsent[];
  createdAt: string;
  /** Vai trò quản trị (mục 7.1); null = người dùng thường. */
  adminRole: "admin" | "moderator" | "editor" | null;
  twoFactorEnabled: boolean;
};

export type AuthResponse = { user: Me };

export type MenuLink = { label: string; url: string };

export type Banner = { id: string; title: string; imageUrl: string; imageUrlSmall: string; width: number; height: number; linkUrl: string | null };

/** postingOpen: người dùng thường được đăng tin; false = chỉ shop (tài khoản quản trị) đăng — ẩn nút "Đăng tin". */
/** shopZaloUrl: link Zalo của shop (cấu hình shop.zalo), null = chưa cấu hình. */
/** shopPhone / shopAddress: phần Liên hệ ở chân trang (shop.phone, shop.address), null = ẩn dòng đó. */
export type SiteContent = {
  headerMenu: MenuLink[];
  footerMenu: MenuLink[];
  homeBanners: Banner[];
  postingOpen: boolean;
  shopZaloUrl?: string | null;
  shopPhone?: string | null;
  shopAddress?: string | null;
  /** Giờ mở cửa (shop.hours), chữ tự do; null = ẩn. */
  shopHours?: string | null;
  /** Thông tin hộ kinh doanh (shop.business); null = chưa điền → ẩn. Từng trường rỗng thì ẩn trường đó. */
  shopBusiness?: BusinessInfo | null;
  /** Link Facebook / TikTok của shop; null = ẩn. */
  shopFacebook?: string | null;
  shopTiktok?: string | null;
};

/** regIssued: ngày cấp + nơi cấp, chữ tự do. taxCode: 10 số hoặc 10 số-3 số. */
export type BusinessInfo = { name: string; regNo: string; regIssued: string; taxCode: string };

export type ContentPage = {
  slug: string;
  title: string;
  version: number;
  body: string;
  publishedAt: string;
  legalDocument: string | null;
  changeNote: string | null;
};

export type PageVersionSummary = { version: number; title: string; publishedAt: string; changeNote: string | null; consentVersion: string | null };

export type LoginProvider = { name: string; label: string };

export type SessionInfo = {
  id: string;
  method: string;
  device: string | null;
  ip: string | null;
  createdAt: string;
  lastSeenAt: string;
  isCurrent: boolean;
};

export type AuditEntry = {
  action: string;
  field: string | null;
  oldValue: string | null;
  newValue: string | null;
  at: string;
  ip: string | null;
  device: string | null;
};

export type AuditPage = { items: AuditEntry[]; nextBefore: number | null };

// ---- Đăng tin / quản lý tin (người bán) ----

export type Ward = { code: string; provinceCode: string; name: string; slug: string; latitude: number; longitude: number };

export type UploadedImage = { id: string; url: string; thumbUrl: string; width: number; height: number };

export type ListingInput = {
  categorySlug: string | null;
  title: string | null;
  description: string | null;
  price: number | null;
  isNegotiable: boolean;
  attributes: Record<string, string | string[] | number | null>;
  wardCode: string | null;
  youtubeUrl: string | null;
  imageIds: string[];
  delivery?: string[] | null;
  shippingFee?: string | null;
};

export type EditableListing = {
  seq: number;
  slug: string;
  status: string;
  statusReason: string | null;
  data: ListingInput;
  provinceCode: string;
  images: UploadedImage[];
  draft: { data: unknown; updatedAt: string } | null;
};

export type SubmitResult = { seq: number; slug: string; status: string };

export type DuplicateInfo = { seq: number; slug: string; title: string; status: string; nextBumpAt: string | null };

export type MyListingItem = {
  seq: number;
  slug: string;
  title: string;
  price: number;
  isNegotiable: boolean;
  status: "Active" | "Pending" | "Hidden" | "Sold" | "Expired" | "Rejected" | "Removed" | "Suspended";

  statusReason: string | null;
  coverUrl: string | null;
  views: number;
  favorites: number;
  contacts: number;
  bumpedAt: string;
  expiresAt: string | null;
  nextBumpAt: string | null;
  updatedAt: string;
};

export type SellerQuota = { postedToday: number; dailyLimit: number; bumpsToday: number; bumpDailyLimit: number; bumpCooldownHours: number };

export type MyListingsPage = { items: MyListingItem[]; counts: Record<string, number>; quota: SellerQuota };

// ---------------------------------------------------------------- Yêu thích, theo dõi, chặn, thông báo (mục 6.5, 6.6)

export type FavoriteState = { favorited: boolean; favoriteCount: number };

export type SellerRelation = { userId: string; following: boolean; blocked: boolean; followerCount: number };

export type RelatedUser = { id: string; username: string; displayName: string; avatarUrl: string | null; since: string };

export type AppNotification = {
  id: number;
  category: string;
  title: string;
  body: string;
  linkPath: string | null;
  createdAt: string;
  isRead: boolean;
};

export type NotificationsPage = { items: AppNotification[]; nextBefore: number | null; unread: number };
