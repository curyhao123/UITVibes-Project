// Shared backend DTO types used by multiple service modules

export interface BE_RegisterRequest {
  email: string;
  username: string;
  password: string;
}

export interface BE_GoogleLoginRequest {
  /** Authorization code returned by Google in the OAuth callback. */
  code: string;
  /** PKCE code_verifier that was used to mint the auth request. */
  codeVerifier: string;
  /** The exact redirectUri used to start the OAuth flow. Must match the one sent to Google's token endpoint. */
  redirectUri: string;
  /** "web" | "ios" | "android" — used by backend to pick the right ClientId. */
  platform: "web" | "ios" | "android";
}

export interface BE_LoginRequest {
  email: string;
  password: string;
}

export interface BE_ForgotPasswordRequest {
  email: string;
}

export interface BE_ResetPasswordRequest {
  email: string;
  otpCode: string;
  newPassword: string;
}

export interface BE_AuthResponse {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  user: {
    id: string;
    email: string;
    username: string;
    role: string; // "User" | "Admin"
  };
}

export interface BE_UserProfile {
  id: string;
  userId: string;
  displayName: string;
  bio: string;
  avatarUrl: string;
  coverImageUrl: string;
  dateOfBirth: string | null;
  location: string;
  website: string;
  fullName: string;
  gender: string;
  socialLinks: { platform: string; url: string }[];
}

/** Vì sao người này được gợi ý — dùng để hiển thị dòng phụ dưới tên. */
export type BE_SuggestedReason = "Mutual" | "Affinity" | "Popular";

/** Một người trong danh sách gợi ý theo dõi (`GET /user/suggested`). */
export interface BE_SuggestedUser {
  userId: string;
  displayName: string | null;
  avatarUrl: string | null;
  bio: string | null;
  followersCount: number;
  mutualCount: number;
  isFollowing: boolean;
  reason: BE_SuggestedReason;
}

/** BE có thể trả camelCase hoặc PascalCase tùy cấu hình JSON */
export function normalizeAvatarUrlFromProfile(profile: BE_UserProfile): string {
  if (!profile) return "";
  const raw = profile as unknown as Record<string, unknown>;
  const v = profile.avatarUrl ?? raw.avatarUrl ?? raw.AvatarUrl;
  return typeof v === "string" ? v.trim() : "";
}

export function normalizeCoverUrlFromProfile(profile: BE_UserProfile): string {
  if (!profile) return "";
  const raw = profile as unknown as Record<string, unknown>;
  const v = profile.coverImageUrl ?? raw.coverImageUrl ?? raw.CoverImageUrl;
  return typeof v === "string" ? v.trim() : "";
}

/** PUT /user/userprofile/me — body matches UpdateProfileRequest (camelCase JSON) */
export interface BE_UpdateProfileRequest {
  displayName?: string;
  bio?: string;
  avatarUrl?: string;
  coverImageUrl?: string;
  dateOfBirth?: string | null;
  location?: string;
  website?: string;
  fullName?: string;
  gender?: string;
}

export interface BE_RecentSearchItem {
  userId: string;
  displayName: string;
  bio: string;
  avatarUrl: string;
  followersCount: number;
}

export interface BE_SearchUserProfileDto {
  userId: string;
  displayName: string;
  bio: string;
  avatarUrl: string;
  avatarPublicId: string;
  followersCount: number;
}

/** PUT /user/userprofile/me/bio */
export interface BE_UpdateBioRequest {
  bio?: string | null;
}

export interface BE_FollowerListDto {
  userId: string;
  displayName: string;
  avatarUrl: string;
  followedAt: string;
}

export interface BE_FriendListDto {
  userId: string;
  displayName: string;
  avatarUrl: string | null;
}

export interface BE_FollowStats {
  userId: string;
  displayName: string;
  avatarUrl: string;
  followersCount: number;
  followingCount: number;
  postsCount: number;
  isFollowing: boolean;
  isFollowedBy: boolean;
}

export interface BE_HashtagDto {
  id: string;
  name: string;
  normalizedName: string;
  usageCount: number;
  createdAt: string;
  lastUsedAt: string;
}

/** Author summary the feed endpoints embed so the app needs no per-author request. */
export interface BE_PostAuthor {
  userId: string;
  displayName: string;
  fullName: string;
  avatarUrl: string;
  isFollowedByCurrentUser: boolean;
}

export interface BE_PostResponse {
  id: string;
  userId: string;
  author?: BE_PostAuthor | null;
  content: string;
  visibility: string;
  location: string;
  likesCount: number;
  commentsCount: number;
  sharesCount: number;
  viewsCount: number;
  repostCount: number;
  createdAt: string;
  updatedAt: string;
  media: {
    id: string;
    type: string;
    url: string;
    thumbnailUrl: string | null;
    displayOrder: number;
    width: number | null;
    height: number | null;
    duration: number | null;
  }[];
  hashtags: string[];
  isLikedByCurrentUser: boolean;
  isBookmarkedByCurrentUser: boolean;
  isRepostedByCurrentUser: boolean;
  originalPost: BE_PostResponse | null;
  /** Trạng thái kiểm duyệt — chỉ tác giả thấy. */
  moderationStatus?: string;
  /** Lý do bị từ chối / cần xem xét — chỉ tác giả thấy. */
  moderationReason?: string | null;
  /** Id bản ghi kiểm duyệt — cần để gửi khiếu nại (appeal). */
  moderationResultId?: string | null;
}

export interface BE_CommentResponse {
  id: string;
  userId: string;
  content: string;
  imageUrl?: string | null;
  likesCount: number;
  repliesCount?: number;
  isLikedByCurrentUser: boolean;
  createdAt: string;
  updatedAt?: string;
  replies: BE_CommentResponse[];
  parentCommentId: string | null; // PascalCase from backend
  postId?: string;
  isDeleted?: boolean;
  /** Trạng thái kiểm duyệt — chỉ tác giả thấy. */
  moderationStatus?: string;
  /** Lý do bị từ chối / cần xem xét — chỉ tác giả thấy. */
  moderationReason?: string | null;
  /** Id bản ghi kiểm duyệt — cần để gửi khiếu nại (appeal). */
  moderationResultId?: string | null;
}

export interface BE_CommentLikeResponse {
  likeId: string;
  commentId: string;
  userId: string;
  totalLikes: number;
  createdAt: string;
}

export interface BE_ConversationResponse {
  id: string;
  type: "Private" | "Group";
  name: string | null;
  avatarUrl: string | null;
  lastMessageContent: string | null;
  lastMessageSenderId: string | null;
  lastMessageAt: string | null;
  unreadCount: number;
  createdAt: string;
  members?: {
    userId: string;
    role: string;
    nickname: string | null;
    lastReadAt: string | null;
    joinedAt: string;
    displayName?: string | null;
    avatarUrl?: string | null;
  }[];
  updatedAt?: string;
  isMuted?: boolean;
  isPinned?: boolean;
  adminIds?: string[];
}

export interface BE_MessageResponse {
  id: string;
  conversationId: string;
  senderId: string;
  content: string | null;
  type: string;
  mediaUrl: string | null;
  fileName: string | null;
  fileSize: number | null;
  replyToMessageId: string | null;
  replyToMessage: BE_MessageResponse | null;
  isEdited: boolean;
  isDeleted: boolean;
  readBy: { userId: string; readAt: string }[];
  createdAt: string;
  editedAt: string | null;
}

export interface BE_ConversationMemberDto {
  userId: string;
  role: string;
  nickname: string | null;
  lastReadAt: string | null;
  joinedAt: string;
  displayName?: string | null;
  avatarUrl?: string | null;
}

export interface BE_LikeResponse {
  likeId: string;
  postId: string;
  userId: string;
  totalLikes: number;
  createdAt: string;
}

export interface BE_LikeDto {
  likeId: string;
  postId: string;
  userId: string;
  displayName: string;
  avatarUrl: string;
  createdAt: string;
}

export interface CreatePostBody {
  content: string;
  location?: string;
  visibility?: number;
  media?: {
    type: number;
    url: string;
    publicId?: string;
    thumbnailUrl?: string;
    displayOrder?: number;
    width?: number;
    height?: number;
  }[];
}

export interface BE_RepostResponse {
  repostId: string;
  originalPostId: string;
  userId: string;
  totalReposts: number;
  createdAt: string;
}

export interface BE_RepostStatusResponse {
  postId: string;
  hasReposted: boolean;
}

// ============ STORY TYPES ============

export interface BE_StoryFeedItem {
  id: string;
  userId: string;
  displayName: string;
  avatarUrl: string;
  expiresAt: string;
  isViewed: boolean;
  previewUrl: string;
  totalItems: number;
  createdAt: string;
}

export interface BE_StoryDetailResponse {
  id: string;
  userId: string;
  displayName: string;
  avatarUrl: string;
  expiresAt: string;
  createdAt: string;
  items: BE_StoryItemDetail[];
}

export interface BE_StoryItemDetail {
  id: string;
  type: number; // 0 = image, 1 = video
  url: string;
  thumbnailUrl: string | null;
  displayOrder: number;
  duration: number | null;
  createdAt: string;
}

// ============ REPORT TYPES ============

export type ReportReason =
  | 'Spam'
  | 'Fake Account'
  | 'Harassment or Bullying'
  | 'Inappropriate Content'
  | 'Scam or Fraud'
  | 'Hate Speech'
  | 'Other';

export const REPORT_REASONS: ReportReason[] = [
  'Spam',
  'Fake Account',
  'Harassment or Bullying',
  'Inappropriate Content',
  'Scam or Fraud',
  'Hate Speech',
  'Other',
];

/** Request body for POST /user/reports — mirrors backend ReportUserRequest */
export interface BE_ReportUserRequest {
  TargetUserId: string;
  Reason: ReportReason;
  AdditionalDetails?: string;
}

/** Response from the report endpoint */
export interface BE_ReportUserResponse {
  success: boolean;
  message?: string;
}

// ============ ADMIN TYPES ============

export type AdminReportStatus = "Pending" | "Resolved" | "Dismissed";

export interface BE_UserReport {
  id: string;
  reporterUserId: string;
  reportedUserId: string;
  reporterDisplayName: string;
  reportedDisplayName: string;
  reason: string;
  additionalDetails: string | null;
  createdAt: string;
  status: AdminReportStatus;
  adminNote: string | null;
  resolvedAt: string | null;
}

export interface BE_PostReport {
  id: string;
  postId: string;
  reporterId: string;
  reporterDisplayName: string;
  postContent: string;
  postMediaUrls: string[];
  reason: string;
  createdAt: string;
  status: AdminReportStatus;
  adminNote: string | null;
  resolvedAt: string | null;
}

export interface BE_AdminUserProfile {
  id: string;
  userId: string;
  displayName: string;
  bio: string;
  avatarUrl: string;
  coverImageUrl: string;
  dateOfBirth: string | null;
  location: string;
  website: string;
  fullName: string;
  gender: string;
  isActive: boolean;
  isBanned: boolean;
  isVerified: boolean;
  createdAt: string;
  followersCount: number;
  followingCount: number;
  postsCount: number;
}

// ============ BOOKMARK TYPES ============

export interface BE_PostViewEntry {
  postId: string;
  dwellMs: number;
}

export interface BE_RecordPostViewsRequest {
  views: BE_PostViewEntry[];
}

export interface BE_BookmarkResponse {
  id: string;
  postId: string;
  userId: string;
  collection: string | null;
  createdAt: string;
  post: BE_PostResponse | null;
}
