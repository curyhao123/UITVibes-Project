import React, { useState, useEffect, useCallback, useRef } from "react";
import {
  View,
  Text,
  TextInput,
  FlatList,
  TouchableOpacity,
  StyleSheet,
  Image,
  ActivityIndicator,
} from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { Feather } from "@expo/vector-icons";
import { useLocalSearchParams, useRouter } from "expo-router";
import { StaticPremiumHeader } from "../../components/StaticPremiumHeader";
import { useApp } from "../../context/AppContext";
import {
  searchUsers,
  getPosts,
  searchHashtags,
  getTrendingHashtags,
  getPostsByHashtag,
  getRecentSearches,
  saveRecentSearch,
  removeRecentSearch,
  clearAllRecentSearches,
  isFollowing,
  getSuggestedUsers,
} from "../../services/api";
import { User, Post } from "../../data/mockData";
import type { SuggestedUser } from "../../services/userService";
import { RecentSearch } from "../../services/session";
import { layoutPadding, borderRadius, shadows, type ThemeColors } from "../../constants/theme";
import { Typography } from "../../constants/typography";
import { useTheme } from "../../context/ThemeContext";
import { getHashtagColor } from "../../utils/hashtagColor";
import defaultAvatar from "../../assets/images/default-avatar.png";
import { useThemedStyles } from '../../hooks/useThemedStyles';
import { useOpenProfile } from "../../hooks/useOpenProfile";
import { semanticSearch, fetchSearchPreviews } from "../../services/searchService";
import type { BE_SearchResultItem } from "../../services/searchTypes";

type HashtagOption = {
  id: string;
  name: string;
  usageCount: number;
};

export default function SearchScreen() {
  const styles = useThemedStyles(createStyles);
  const router = useRouter();
  const openProfile = useOpenProfile();
  const { colors } = useTheme();
  // `ts` changes on every hashtag tap so re-tapping the same tag still re-runs the search.
  const { hashtag: hashtagParam, ts: hashtagParamTs } = useLocalSearchParams<{ hashtag?: string; ts?: string }>();
  const { toggleFollow, currentUser } = useApp();
  const [searchQuery, setSearchQuery] = useState("");
  const [users, setUsers] = useState<User[]>([]);
  const [posts, setPosts] = useState<Post[]>([]);
  const [activeTab, setActiveTab] = useState<"posts" | "users">("users");
  const [isSearching, setIsSearching] = useState(false);
  const [recentSearches, setRecentSearches] = useState<RecentSearch[]>([]);
  const [isLoadingRecent, setIsLoadingRecent] = useState(false);
  const [isLoadingPosts, setIsLoadingPosts] = useState(false);
  const [isLoadingHashtags, setIsLoadingHashtags] = useState(false);
  const [hashtagResults, setHashtagResults] = useState<HashtagOption[]>([]);
  const [trendingHashtags, setTrendingHashtags] = useState<HashtagOption[]>([]);
  const [selectedHashtag, setSelectedHashtag] = useState<string | null>(null);
  const [semanticResults, setSemanticResults] = useState<BE_SearchResultItem[]>([]);
  const [suggestedPeople, setSuggestedPeople] = useState<SuggestedUser[]>([]);

  const mapHashtagOptions = (
    items: { id: string; name: string; usageCount: number }[],
  ): HashtagOption[] =>
    items.map((item) => ({
      id: item.id,
      name: item.name,
      usageCount: item.usageCount,
    }));

  const normalizeHashtagName = (value: string): string =>
    value.trim().replace(/^#+/, "");

  const loadRecentSearches = useCallback(async () => {
    setIsLoadingRecent(true);
    try {
      const searches = await getRecentSearches();
      setRecentSearches(searches || []);
    } catch {
      setRecentSearches([]);
    } finally {
      setIsLoadingRecent(false);
    }
  }, []);

  const loadPostsFeed = useCallback(async () => {
    setIsLoadingPosts(true);
    try {
      const allPosts = await getPosts();
      setPosts(allPosts || []);
    } catch {
      setPosts([]);
    } finally {
      setIsLoadingPosts(false);
    }
  }, []);

  const loadTrendingHashtags = useCallback(async () => {
    setIsLoadingHashtags(true);
    try {
      const data = await getTrendingHashtags(0, 10);
      setTrendingHashtags(mapHashtagOptions(data || []));
    } catch {
      setTrendingHashtags([]);
    } finally {
      setIsLoadingHashtags(false);
    }
  }, []);

  const loadSuggestedPeople = useCallback(async () => {
    try {
      const people = await getSuggestedUsers(12);
      setSuggestedPeople(people);
    } catch {
      setSuggestedPeople([]);
    }
  }, []);

  const loadInitialData = useCallback(async () => {
    try {
      await Promise.all([
        loadPostsFeed(),
        loadTrendingHashtags(),
        loadRecentSearches(),
        loadSuggestedPeople(),
      ]);
    } catch (e) {
      console.warn("[Search] loadInitialData error:", e);
    }
  }, [loadPostsFeed, loadTrendingHashtags, loadRecentSearches, loadSuggestedPeople]);

  useEffect(() => {
    loadInitialData();
  }, [loadInitialData]);

  const runSearch = useCallback(
    async (query: string, tab: "posts" | "users") => {
      const trimmed = query.trim();

      if (tab === "users") {
        setIsSearching(true);
        try {
          if (trimmed) {
            const results = await searchUsers(trimmed);
            setUsers(results || []);
          } else {
            setUsers([]);
            await loadRecentSearches();
          }
        } catch {
          setUsers([]);
        } finally {
          setIsSearching(false);
        }
        return;
      }

      // Posts tab
      if (!trimmed) {
        setSelectedHashtag(null);
        setHashtagResults([]);
        setSemanticResults([]);
        await loadPostsFeed();
        return;
      }

      if (trimmed.startsWith("#")) {
        const hashtagQuery = normalizeHashtagName(trimmed);
        setSelectedHashtag(null);
        setPosts([]);
        setSemanticResults([]);
        if (!hashtagQuery) {
          setHashtagResults([]);
          return;
        }

        setIsLoadingHashtags(true);
        try {
          const results = await searchHashtags(hashtagQuery);
          setHashtagResults(mapHashtagOptions(results || []));
        } catch {
          setHashtagResults([]);
        } finally {
          setIsLoadingHashtags(false);
        }
        return;
      }

      setHashtagResults([]);
      setSelectedHashtag(null);
      setIsLoadingPosts(true);
      try {
        // Tìm ngữ nghĩa (vector + full-text + trigram) — fallback về lọc client
        // nếu SearchService chưa sẵn sàng.
        const response = await semanticSearch(trimmed);
        if (response.items.length > 0) {
          // Index chỉ lưu text nên cần bù ảnh từ PostService để hiển thị
          // dạng lưới đồng bộ với tìm kiếm thường.
          const previews = await fetchSearchPreviews(response.items);
          setSemanticResults(
            response.items.map((item) => {
              const preview = previews.get(`${item.targetType}:${item.targetId}`);
              return {
                ...item,
                thumbnailUrl: preview?.thumbnailUrl ?? null,
                likesCount: preview?.likesCount ?? 0,
              };
            }),
          );
          setPosts([]);
          return;
        }

        const allPosts = await getPosts();
        const lower = trimmed.toLowerCase();
        const filtered = (allPosts || []).filter((post) => {
          const caption = post.caption?.toLowerCase() ?? "";
          const tags = (post.tags || []).some((t) =>
            t.toLowerCase().includes(lower),
          );
          return caption.includes(lower) || tags;
        });
        setSemanticResults([]);
        setPosts(filtered);
      } catch {
        setPosts([]);
      } finally {
        setIsLoadingPosts(false);
      }
    },
    [loadPostsFeed, loadRecentSearches],
  );

  const debounceTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const handleSearch = useCallback(
    (query: string) => {
      setSearchQuery(query);
      if (debounceTimer.current) clearTimeout(debounceTimer.current);
      debounceTimer.current = setTimeout(async () => {
        await runSearch(query, activeTab);
      }, 350);
    },
    [activeTab, runSearch],
  );

  useEffect(() => {
    if (activeTab === "posts" && selectedHashtag) {
      void loadHashtagPosts(selectedHashtag);
      return;
    }
    void runSearch(searchQuery, activeTab);
  }, [activeTab, runSearch]);

  const handleUserClick = async (user: User) => {
    await saveRecentSearch({
      userId: user.id,
      displayName: user.displayName,
      bio: user.bio || "",
      avatarUrl: user.avatar || "",
      followersCount: user.followers,
    });
    openProfile(user.id);
  };

  const handleRecentClick = async (item: RecentSearch) => {
    await removeRecentSearch(item.userId);
    await saveRecentSearch(item);
    openProfile(item.userId);
  };

  const handleRemoveRecent = async (userId: string, e: any) => {
    e.stopPropagation();
    await removeRecentSearch(userId);
    setRecentSearches((prev) => prev.filter((s) => s.userId !== userId));
  };

  const handleClearAll = async () => {
    await clearAllRecentSearches();
    setRecentSearches([]);
  };

  const handleSuggestedFollow = async (userId: string) => {
    setSuggestedPeople((prev) => prev.filter((u) => u.id !== userId));
    try {
      await toggleFollow(userId);
    } catch {
      await loadSuggestedPeople();
    }
  };

  const handleFollowToggle = async (userId: string) => {
    setUsers((prev) =>
      prev.map((u) => {
        if (u.id === userId) {
          return {
            ...u,
            isFollowing: !u.isFollowing,
            followers: u.isFollowing ? u.followers - 1 : u.followers + 1,
          };
        }
        return u;
      }),
    );

    await toggleFollow(userId);
    const serverState = isFollowing(userId);
    setUsers((prev) =>
      prev.map((u) =>
        u.id === userId ? { ...u, isFollowing: serverState } : u,
      ),
    );
  };

  const loadHashtagPosts = async (hashtag: string) => {
    setIsLoadingPosts(true);
    try {
      const results = await getPostsByHashtag(hashtag, 0, 30);
      setPosts(results);
    } finally {
      setIsLoadingPosts(false);
    }
  };

  const selectHashtag = (name: string) => {
    const normalized = normalizeHashtagName(name);
    if (!normalized) return null;
    setSearchQuery(`#${normalized}`);
    setSelectedHashtag(normalized);
    setHashtagResults([]);
    return normalized;
  };

  const handleHashtagSelect = async (tag: HashtagOption) => {
    const normalized = selectHashtag(tag.name);
    if (normalized) await loadHashtagPosts(normalized);
  };

  useEffect(() => {
    if (!hashtagParam) return;
    const normalized = selectHashtag(hashtagParam);
    if (!normalized) return;
    // Switching tabs lets the tab effect load the hashtag's posts; otherwise load them here.
    if (activeTab === "posts") {
      void loadHashtagPosts(normalized);
    } else {
      setActiveTab("posts");
    }
  }, [hashtagParam, hashtagParamTs]);

  const renderRecentItem = ({ item }: { item: RecentSearch }) => (
    <TouchableOpacity
      style={styles.recentItem}
      onPress={() => handleRecentClick(item)}
    >
      <Image
        source={item.avatarUrl ? { uri: item.avatarUrl } : defaultAvatar}
        style={styles.recentAvatar}
      />
      <View style={styles.recentInfo}>
        <Text style={[styles.recentDisplayName, { color: colors.text }]} numberOfLines={1}>
          {item.displayName}
        </Text>
        {item.bio ? (
          <Text style={[styles.recentBio, { color: colors.textSecondary }]} numberOfLines={1}>
            {item.bio}
          </Text>
        ) : null}
      </View>
      <TouchableOpacity
        style={styles.recentRemoveBtn}
        onPress={(e) => handleRemoveRecent(item.userId, e)}
        hitSlop={{ top: 10, bottom: 10, left: 10, right: 10 }}
      >
        <Feather
          name="x"
          size={16}
          color={colors.iconMuted}
          strokeWidth={2}
        />
      </TouchableOpacity>
    </TouchableOpacity>
  );

  const renderUserItem = ({ item }: { item: User }) => (
    <TouchableOpacity
      style={[styles.userItem, { backgroundColor: colors.surface, borderBottomColor: colors.border }]}
      onPress={() => handleUserClick(item)}
    >
      <Image
        source={item.avatar ? { uri: item.avatar } : defaultAvatar}
        style={styles.avatar}
      />
      <View style={styles.userInfo}>
        <Text style={[styles.displayNameHandle, { color: colors.text }]}>@{item.displayName}</Text>
        {item.bio ? (
          <Text style={[styles.userBio, { color: colors.textSecondary }]} numberOfLines={1}>
            {item.bio}
          </Text>
        ) : null}
      </View>
      {item.id !== currentUser?.id && (
        <TouchableOpacity
          style={[
            styles.followButton,
            item.isFollowing && [styles.followingButton, { backgroundColor: colors.border }],
          ]}
          onPress={() => handleFollowToggle(item.id)}
        >
          <Text
            style={[styles.followText, item.isFollowing && [styles.followingText, { color: colors.text }]]}
          >
            {item.isFollowing ? "Following" : "Follow"}
          </Text>
        </TouchableOpacity>
      )}
    </TouchableOpacity>
  );

  const renderPostItem = ({ item }: { item: Post }) => (
    <TouchableOpacity
      style={styles.postItem}
      onPress={() => router.push(`/post/${item.id}` as any)}
    >
      {item.image ? (
        <Image source={{ uri: item.image }} style={styles.postImage} />
      ) : (
        <View style={[styles.postImageFallback, { backgroundColor: colors.surface }]}>
          <Text
            style={[styles.postFallbackText, { color: colors.textMuted }]}
            numberOfLines={3}
          >
            {item.caption}
          </Text>
        </View>
      )}
      <View style={styles.postOverlay}>
        <Feather name="heart" size={14} color="white" />
        <Text style={styles.postOverlayText}>{item.likes}</Text>
      </View>
    </TouchableOpacity>
  );

  const renderSemanticItem = ({ item }: { item: BE_SearchResultItem }) => (
    <TouchableOpacity
      style={styles.postItem}
      onPress={() => router.push(`/post/${item.targetId}` as any)}
      activeOpacity={0.8}
    >
      {item.thumbnailUrl ? (
        <Image source={{ uri: item.thumbnailUrl }} style={styles.postImage} />
      ) : (
        // Bài không có ảnh → hiện nền trơn kèm caption để ô lưới không bị trống.
        <View style={[styles.postImageFallback, { backgroundColor: colors.surface }]}>
          <Text
            style={[styles.postFallbackText, { color: colors.textMuted }]}
            numberOfLines={3}
          >
            {item.content}
          </Text>
        </View>
      )}
      <View style={styles.postOverlay}>
        <Feather name="heart" size={14} color="white" />
        <Text style={styles.postOverlayText}>{item.likesCount ?? 0}</Text>
      </View>
    </TouchableOpacity>
  );

  const showRecentSearches =
    activeTab === "users" && !searchQuery.trim() && !isSearching;

  const showHashtagSearch =
    activeTab === "posts" &&
    searchQuery.trim().startsWith("#") &&
    !selectedHashtag;

  const showTrendingHashtags =
    activeTab === "posts" && !searchQuery.trim() && trendingHashtags.length > 0;

  const renderTrendingHashtag = ({ item }: { item: HashtagOption }) => {
    const tagColor = getHashtagColor(item.name, colors.hashtagPalette);
    return (
      <TouchableOpacity
        style={[styles.trendingChip, { backgroundColor: `${tagColor}1F` }]}
        onPress={() => handleHashtagSelect(item)}
      >
        <Text style={[styles.trendingChipText, { color: tagColor }]}>#{item.name}</Text>
      </TouchableOpacity>
    );
  };

  const renderHashtagItem = ({ item }: { item: HashtagOption }) => (
    <TouchableOpacity
      style={[styles.hashtagItem, { backgroundColor: colors.surface, borderBottomColor: colors.border }]}
      onPress={() => handleHashtagSelect(item)}
    >
      <Text style={[styles.hashtagName, { color: getHashtagColor(item.name, colors.hashtagPalette) }]}>#{item.name}</Text>
      <Text style={[styles.hashtagCount, { color: colors.textMuted }]}>{item.usageCount} posts</Text>
    </TouchableOpacity>
  );

  const renderPostsContent = () => {
    if (showHashtagSearch) {
      if (isLoadingHashtags) {
        return (
          <View style={styles.loadingContainer}>
            <ActivityIndicator size="small" color={colors.primary} />
          </View>
        );
      }

      if (hashtagResults.length === 0) {
        return (
          <View style={styles.emptyContainer}>
            <Feather
              name="hash"
              size={48}
              color={colors.border}
              strokeWidth={1.5}
            />
            <Text style={[styles.emptyTitle, { color: colors.text }]}>No hashtags found</Text>
            <Text style={[styles.emptySubtitle, { color: colors.textMuted }]}>Try a different hashtag</Text>
          </View>
        );
      }

      return (
        <FlatList
        key="hashtag-results"
        data={hashtagResults}
        renderItem={renderHashtagItem}
        keyExtractor={(item) => item.id}
        showsVerticalScrollIndicator={false}
      />
      );
    }

    if (isLoadingPosts) {
      return (
        <View style={styles.loadingContainer}>
          <ActivityIndicator size="small" color={colors.primary} />
        </View>
      );
    }

    if (semanticResults.length > 0) {
      return (
        <FlatList
          key="semantic-results"
          data={semanticResults}
          renderItem={renderSemanticItem}
          keyExtractor={(item) => `${item.targetId}-${item.targetType}`}
          numColumns={3}
          showsVerticalScrollIndicator={false}
          contentContainerStyle={styles.semanticListContent}
        />
      );
    }

    return (
      <FlatList
        key="post-grid"
        data={posts}
        renderItem={renderPostItem}
        keyExtractor={(item) => item.id}
        numColumns={3}
        showsVerticalScrollIndicator={false}
        ListHeaderComponent={
          showTrendingHashtags ? (
            <View style={styles.trendingSection}>
              <View style={styles.trendingHeader}>
                <Text style={[styles.trendingTitle, { color: colors.text }]}>Trending hashtags</Text>
              </View>
              <FlatList
                data={trendingHashtags}
                renderItem={renderTrendingHashtag}
                keyExtractor={(item) => item.id}
                horizontal
                showsHorizontalScrollIndicator={false}
                contentContainerStyle={styles.trendingList}
              />
            </View>
          ) : null
        }
        ListEmptyComponent={
          <View style={styles.emptyContainer}>
            <Feather
              name="grid"
              size={48}
              color={colors.border}
              strokeWidth={1.5}
            />
            <Text style={[styles.emptyTitle, { color: colors.text }]}>No posts found</Text>
            <Text style={[styles.emptySubtitle, { color: colors.textMuted }]}>
              Try a different search term
            </Text>
          </View>
        }
      />
    );
  };

  const renderRecentHeader = () => (
    <View style={styles.recentHeader}>
      <Text style={[styles.recentTitle, { color: colors.text }]}>Recent</Text>
      {recentSearches.length > 0 && (
        <TouchableOpacity onPress={handleClearAll}>
          <Text style={[styles.clearAllText, { color: colors.primary }]}>Clear All</Text>
        </TouchableOpacity>
      )}
    </View>
  );

  const suggestedReasonLabel = (person: SuggestedUser): string => {
    if (person.mutualCount > 0) return `${person.mutualCount} mutual friends`;
    if (person.reason === "Affinity") return "Shares topics you like";
    if (person.followers > 0) return `${person.followers} followers`;
    return "Suggested for you";
  };

  const renderSuggestedItem = ({ item }: { item: SuggestedUser }) => (
    <TouchableOpacity
      style={[styles.suggestedCard, { backgroundColor: colors.surface, borderColor: colors.border }, shadows.sm]}
      onPress={() => openProfile(item.id)}
      activeOpacity={0.92}
    >
      <Image
        source={item.avatar ? { uri: item.avatar } : defaultAvatar}
        style={styles.suggestedAvatar}
      />
      <Text style={[styles.suggestedName, { color: colors.text }]} numberOfLines={1}>
        {item.displayName || "UITVibes user"}
      </Text>
      <Text style={[styles.suggestedReason, { color: colors.textMuted }]} numberOfLines={2}>
        {suggestedReasonLabel(item)}
      </Text>
      <TouchableOpacity
        style={[styles.suggestedFollowBtn, { backgroundColor: colors.primary }]}
        onPress={(e) => {
          e.stopPropagation();
          handleSuggestedFollow(item.id);
        }}
        activeOpacity={0.8}
      >
        <Feather name="user-plus" size={14} color="white" strokeWidth={2.2} />
        <Text style={styles.suggestedFollowText}>Follow</Text>
      </TouchableOpacity>
    </TouchableOpacity>
  );

  const renderRecentList = () => {
    if (isLoadingRecent) {
      return (
        <View style={styles.loadingContainer}>
          <ActivityIndicator size="small" color={colors.primary} />
        </View>
      );
    }

    // Chưa có lịch sử tìm kiếm → gợi ý người để theo dõi thay vì màn hình trống.
    if (recentSearches.length === 0) {
      return (
        <FlatList
          data={suggestedPeople}
          renderItem={renderSuggestedItem}
          keyExtractor={(item) => item.id}
          numColumns={2}
          columnWrapperStyle={styles.suggestedRow}
          showsVerticalScrollIndicator={false}
          contentContainerStyle={styles.suggestedGridContent}
          ListHeaderComponent={
            suggestedPeople.length > 0 ? (
              <View style={styles.suggestedHeader}>
                <View style={styles.suggestedHeaderTitleRow}>
                  <Feather name="award" size={17} color={colors.primary} strokeWidth={2} />
                  <Text style={[styles.suggestedHeaderTitle, { color: colors.text }]}>
                    People you may know
                  </Text>
                </View>
                <Text style={[styles.suggestedHeaderSubtitle, { color: colors.textMuted }]}>
                  Based on friends and topics you like
                </Text>
              </View>
            ) : null
          }
          ListEmptyComponent={
            <View style={styles.emptyContainer}>
              <Feather
                name="search"
                size={48}
                color={colors.border}
                strokeWidth={1.5}
              />
              <Text style={[styles.emptyTitle, { color: colors.text }]}>No recent searches</Text>
              <Text style={[styles.emptySubtitle, { color: colors.textMuted }]}>
                Search for people you want to find
              </Text>
            </View>
          }
        />
      );
    }

    return (
      <FlatList
        data={recentSearches}
        renderItem={renderRecentItem}
        keyExtractor={(item) => item.userId}
        showsVerticalScrollIndicator={false}
        ListHeaderComponent={renderRecentHeader}
        contentContainerStyle={styles.recentListContent}
      />
    );
  };

  return (
    <SafeAreaView style={[styles.container, { backgroundColor: colors.background }]} edges={["top"]}>
      <StaticPremiumHeader
        title="Search"
        largeTitle
      />

      {/* Search Bar */}
      <View style={styles.searchRow}>
        <View style={[styles.searchContainer, { backgroundColor: colors.borderLight }]}>
          <Feather
            name="search"
            size={18}
            color={colors.iconMuted}
            strokeWidth={2}
          />
          <TextInput
            style={[styles.searchInput, { color: colors.text }]}
            placeholder="Search"
            placeholderTextColor={colors.iconMuted}
            value={searchQuery}
            onChangeText={handleSearch}
            autoCapitalize="none"
            autoCorrect={false}
          />
          {searchQuery.length > 0 && (
            <TouchableOpacity onPress={() => handleSearch("")}>
              <Feather
                name="x"
                size={18}
                color={colors.iconMuted}
                strokeWidth={2}
              />
            </TouchableOpacity>
          )}
        </View>

          <TouchableOpacity
            style={[styles.askButton, { backgroundColor: `${colors.primary}1F`, borderColor: `${colors.primary}33` }]}
            onPress={() => router.push("/ask" as any)}
            activeOpacity={0.8}
          >
          <Feather name="zap" size={15} color={colors.primary} strokeWidth={2.2} />
          <Text style={[styles.askButtonText, { color: colors.primary }]}>Ask UITVibes</Text>
        </TouchableOpacity>
      </View>

      {/* Tabs */}
      <View style={styles.tabContainer}>
        <TouchableOpacity
          style={[styles.tab, activeTab === "posts" && styles.tabPill]}
          onPress={() => setActiveTab("posts")}
        >
          <Feather
            name="grid"
            size={20}
            color={activeTab === "posts" ? colors.primary : colors.iconMuted}
            strokeWidth={activeTab === "posts" ? 2.4 : 2}
          />
        </TouchableOpacity>
        <TouchableOpacity
          style={[styles.tab, activeTab === "users" && styles.tabPill]}
          onPress={() => setActiveTab("users")}
        >
          <Feather
            name="users"
            size={20}
            color={activeTab === "users" ? colors.primary : colors.iconMuted}
            strokeWidth={activeTab === "users" ? 2.4 : 2}
          />
        </TouchableOpacity>
      </View>

      {activeTab === "posts" ? (
        <View key="posts-tab">{renderPostsContent()}</View>
      ) : showRecentSearches ? (
        renderRecentList()
      ) : (
        <View key="users-tab">
          {isSearching ? (
            <View style={styles.loadingContainer}>
              <ActivityIndicator size="small" color={colors.primary} />
            </View>
          ) : (
            <FlatList
              data={users}
              renderItem={renderUserItem}
              keyExtractor={(item) => item.id}
              showsVerticalScrollIndicator={false}
              ListEmptyComponent={
                <View style={styles.emptyContainer}>
                  <Feather
                    name="users"
                    size={48}
                    color={colors.border}
                    strokeWidth={1.5}
                  />
                  <Text style={[styles.emptyTitle, { color: colors.text }]}>
                    {searchQuery.length > 0
                      ? `No users found for "@${searchQuery}"`
                      : "Search for people"}
                  </Text>
                  <Text style={[styles.emptySubtitle, { color: colors.textMuted }]}>
                    {searchQuery.length > 0
                      ? "Try a different search term"
                      : "Find friends by their display name"}
                  </Text>
                </View>
              }
            />
          )}
        </View>
      )}
    </SafeAreaView>
  );
}

const createStyles = (colors: ThemeColors) => StyleSheet.create({
  container: {
    flex: 1,
    backgroundColor: colors.background,
  },
  searchIconWrap: {
    width: 40,
    height: 40,
    borderRadius: 20,
    backgroundColor: colors.borderLight,
    alignItems: "center",
    justifyContent: "center",
  },
  searchRow: {
    flexDirection: "row",
    alignItems: "center",
    paddingHorizontal: layoutPadding,
    paddingTop: 8,
    paddingBottom: 10,
    gap: 10,
  },
  searchContainer: {
    flex: 1,
    flexDirection: "row",
    alignItems: "center",
    backgroundColor: colors.borderLight,
    borderRadius: borderRadius.md,
    paddingHorizontal: 12,
    paddingVertical: 9,
  },
  searchInput: {
    ...Typography.body,
    flex: 1,
    marginLeft: 8,
    color: colors.text,
    padding: 0,
  },
  askButton: {
    flexDirection: "row",
    alignItems: "center",
    gap: 6,
    paddingHorizontal: 12,
    paddingVertical: 10,
    borderRadius: borderRadius.full,
    borderWidth: StyleSheet.hairlineWidth,
  },
  askButtonText: {
    ...Typography.body,
    fontSize: 13,
    fontWeight: "700",
  },
  semanticListContent: {
    paddingBottom: 120,
  },
  tabContainer: {
    flexDirection: "row",
    gap: 8,
    paddingHorizontal: layoutPadding,
    paddingVertical: 8,
  },
  tab: {
    flex: 1,
    alignItems: "center",
    justifyContent: "center",
    height: 38,
    borderRadius: borderRadius.md,
  },
  tabPill: {
    backgroundColor: `${colors.primary}1F`,
  },
  postItem: {
    flex: 1 / 3,
    aspectRatio: 1,
    padding: 1,
  },
  postImage: {
    flex: 1,
  },
  /** Ô lưới dùng cho bài không có ảnh — hiện caption trên nền trơn. */
  postImageFallback: {
    flex: 1,
    alignItems: "center",
    justifyContent: "center",
    padding: 6,
  },
  postFallbackText: {
    fontSize: 10,
    lineHeight: 13,
    textAlign: "center",
  },
  postOverlay: {
    position: "absolute",
    top: 0,
    left: 0,
    right: 0,
    bottom: 0,
    justifyContent: "center",
    alignItems: "center",
    flexDirection: "row",
    backgroundColor: "rgba(0,0,0,0.3)",
    opacity: 0,
  },
  postOverlayText: {
    color: "white",
    marginLeft: 4,
    fontWeight: "600",
    fontSize: 12,
  },
  displayNameHandle: {
    fontWeight: "700",
    fontSize: 15,
    color: colors.text,
    letterSpacing: -0.2,
  },
  userBio: {
    color: colors.textSecondary,
    fontSize: 13,
    marginTop: 2,
  },
  nameRow: {
    flexDirection: "row",
    alignItems: "center",
  },
  followButton: {
    backgroundColor: colors.primary,
    paddingHorizontal: 16,
    paddingVertical: 6,
    borderRadius: 8,
  },
  followingButton: {
    backgroundColor: colors.border,
  },
  followText: {
    color: "white",
    fontWeight: "600",
    fontSize: 14,
  },
  followingText: {
    color: colors.text,
  },
  userItem: {
    flexDirection: "row",
    alignItems: "center",
    padding: 12,
    borderBottomWidth: 1,
    borderBottomColor: colors.border,
    backgroundColor: colors.surface,
  },
  avatar: {
    width: 56,
    height: 56,
    borderRadius: 28,
  },
  userInfo: {
    flex: 1,
    marginLeft: 12,
  },
  loadingContainer: {
    flex: 1,
    justifyContent: "center",
    alignItems: "center",
    paddingTop: 40,
  },
  emptyContainer: {
    flex: 1,
    justifyContent: "center",
    alignItems: "center",
    paddingTop: 80,
    paddingHorizontal: 32,
  },
  emptyTitle: {
    ...Typography.body,
    fontWeight: "600",
    color: colors.text,
    textAlign: "center",
    marginTop: 16,
    fontSize: 16,
  },
  emptySubtitle: {
    ...Typography.body,
    color: colors.textMuted,
    textAlign: "center",
    marginTop: 6,
    fontSize: 14,
  },
  emptyText: {
    ...Typography.body,
    color: colors.textMuted,
    textAlign: "center",
  },
  recentHeader: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    paddingHorizontal: layoutPadding,
    paddingTop: 16,
    paddingBottom: 8,
  },
  recentTitle: {
    fontWeight: "700",
    fontSize: 16,
    color: colors.text,
  },
  clearAllText: {
    fontWeight: "600",
    fontSize: 14,
    color: colors.primary,
  },
  recentListContent: {
    paddingBottom: 120,
  },
  recentItem: {
    flexDirection: "row",
    alignItems: "center",
    paddingHorizontal: layoutPadding,
    paddingVertical: 10,
  },
  recentAvatar: {
    width: 44,
    height: 44,
    borderRadius: 22,
  },
  recentInfo: {
    flex: 1,
    marginLeft: 12,
  },
  recentDisplayName: {
    fontWeight: "600",
    fontSize: 15,
    color: colors.text,
  },
  recentBio: {
    fontSize: 13,
    color: colors.textSecondary,
    marginTop: 2,
  },
  recentRemoveBtn: {
    padding: 4,
    marginLeft: 8,
  },
  suggestedHeader: {
    paddingHorizontal: layoutPadding,
    paddingTop: 16,
    paddingBottom: 14,
  },
  suggestedHeaderTitleRow: {
    flexDirection: "row",
    alignItems: "center",
    gap: 8,
  },
  suggestedHeaderTitle: {
    fontSize: 18,
    fontWeight: "800",
    letterSpacing: -0.4,
  },
  suggestedHeaderSubtitle: {
    fontSize: 13,
    marginTop: 4,
    marginLeft: 25,
  },
  suggestedGridContent: {
    paddingHorizontal: layoutPadding,
    paddingBottom: 120,
  },
  suggestedRow: {
    gap: 12,
  },
  suggestedCard: {
    flex: 1,
    alignItems: "center",
    borderWidth: StyleSheet.hairlineWidth,
    borderRadius: borderRadius.lg,
    paddingVertical: 18,
    paddingHorizontal: 10,
    marginBottom: 12,
  },
  suggestedAvatar: {
    width: 64,
    height: 64,
    borderRadius: borderRadius.full,
  },
  suggestedName: {
    fontSize: 15,
    fontWeight: "700",
    letterSpacing: -0.2,
    marginTop: 10,
    maxWidth: "100%",
  },
  suggestedReason: {
    ...Typography.body,
    fontSize: 12,
    textAlign: "center",
    marginTop: 3,
    minHeight: 32,
  },
  suggestedFollowBtn: {
    flexDirection: "row",
    alignItems: "center",
    gap: 5,
    borderRadius: borderRadius.full,
    paddingHorizontal: 14,
    paddingVertical: 7,
    marginTop: 6,
  },
  suggestedFollowText: {
    color: "white",
    fontWeight: "700",
    fontSize: 13,
  },
  trendingSection: {
    paddingVertical: 12,
  },
  trendingHeader: {
    paddingHorizontal: layoutPadding,
    marginBottom: 8,
  },
  trendingTitle: {
    fontWeight: "700",
    fontSize: 16,
    color: colors.text,
  },
  trendingList: {
    paddingHorizontal: layoutPadding,
  },
  trendingChip: {
    paddingHorizontal: 14,
    paddingVertical: 8,
    borderRadius: 18,
    marginRight: 10,
  },
  trendingChipText: {
    fontSize: 13,
    fontWeight: "600",
  },
  hashtagItem: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    paddingHorizontal: layoutPadding,
    paddingVertical: 14,
    borderBottomWidth: 1,
    borderBottomColor: colors.border,
    backgroundColor: colors.surface,
  },
  hashtagName: {
    fontSize: 15,
    fontWeight: "600",
    color: colors.text,
  },
  hashtagCount: {
    fontSize: 13,
    color: colors.textMuted,
  },
});
