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
};

export type CursorPage<T> = { items: T[]; nextCursor: string | null };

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
