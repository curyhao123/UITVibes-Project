import { Feather } from '@expo/vector-icons';
import React, { useRef, useState } from 'react';
import { GestureResponderEvent, Image, Pressable, StyleSheet, Text, TouchableOpacity, View } from 'react-native';
import Animated, {
  useAnimatedStyle,
  useSharedValue,
  withSpring,
} from 'react-native-reanimated';
import { SPRING_BOUNCE, SPRING_GENTLE } from '../animations/spring';
import { Comment } from '../data/mockData';
import { Avatar } from './Avatar';
import { CommentContextMenu } from './CommentContextMenu';
import { MentionText } from './MentionText';
import { PostModerationBadge } from './PostModerationBadge';
import { useTheme } from '../context/ThemeContext';

interface CommentItemProps {
  comment: Comment;
  isReply?: boolean;
  onReply?: (comment: Comment) => void;
  onLike?: (commentId: string) => void;
  onEdit?: (commentId: string) => void;
  onDelete?: (commentId: string) => void;
  /** Mở sheet khiếu nại cho bình luận bị từ chối (chỉ tác giả bình luận thấy). */
  onAppeal?: (comment: Comment) => void;
  currentUserId?: string;
}

export const CommentItem: React.FC<CommentItemProps> = ({
  comment,
  isReply = false,
  onReply,
  onLike,
  onEdit,
  onDelete,
  onAppeal,
  currentUserId,
}) => {
  const { colors } = useTheme();
  const isOwner = currentUserId != null && comment.user.id === currentUserId;

  const [isLiked, setIsLiked] = useState(comment.isLiked ?? false);
  const [likeCount, setLikeCount] = useState(comment.likes);

  // Long-press context menu state
  const [menuVisible, setMenuVisible] = useState(false);
  const longPressTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const pressOrigin = useRef<{ x: number; y: number } | null>(null);
  const hasMoved = useRef(false);

  const LONG_PRESS_DURATION = 500;
  const MOVE_THRESHOLD = 10;

  const formatTimeAgo = (dateString: string): string => {
    const date = new Date(dateString);
    const now = new Date();
    const diffInSeconds = Math.floor((now.getTime() - date.getTime()) / 1000);

    if (diffInSeconds < 60) return 'just now';
    if (diffInSeconds < 3600) return `${Math.floor(diffInSeconds / 60)}m`;
    if (diffInSeconds < 86400) return `${Math.floor(diffInSeconds / 3600)}h`;
    if (diffInSeconds < 604800) return `${Math.floor(diffInSeconds / 86400)}d`;

    return date.toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
  };

  const scale = useSharedValue(1);

  const handleLikePressIn = () => {
    scale.value = withSpring(0.8, SPRING_GENTLE);
  };
  const handleLikePressOut = () => {
    scale.value = withSpring(1.0, SPRING_GENTLE);
  };
  const handleLikePress = () => {
    scale.value = withSpring(1.3, SPRING_BOUNCE, () => {
      scale.value = withSpring(1.0, SPRING_BOUNCE);
    });
    setIsLiked((prev) => !prev);
    setLikeCount((prev) => (isLiked ? prev - 1 : prev + 1));
    onLike?.(comment.id);
  };

  const heartAnimatedStyle = useAnimatedStyle(() => ({
    transform: [{ scale: scale.value }],
  }));

  // ── Long-press handlers ──────────────────────────────────────────────
  const handleLongPressStart = (e: GestureResponderEvent) => {
    if (!isOwner) return;
    hasMoved.current = false;
    pressOrigin.current = { x: e.nativeEvent.pageX, y: e.nativeEvent.pageY };

    longPressTimer.current = setTimeout(() => {
      if (!hasMoved.current) {
        setMenuVisible(true);
      }
    }, LONG_PRESS_DURATION);
  };

  const handleLongPressMove = (e: GestureResponderEvent) => {
    if (!pressOrigin.current) return;
    const dx = Math.abs(e.nativeEvent.pageX - pressOrigin.current.x);
    const dy = Math.abs(e.nativeEvent.pageY - pressOrigin.current.y);
    if (dx > MOVE_THRESHOLD || dy > MOVE_THRESHOLD) {
      hasMoved.current = true;
      if (longPressTimer.current) {
        clearTimeout(longPressTimer.current);
        longPressTimer.current = null;
      }
    }
  };

  const handleLongPressEnd = () => {
    if (longPressTimer.current) {
      clearTimeout(longPressTimer.current);
      longPressTimer.current = null;
    }
    pressOrigin.current = null;
    hasMoved.current = false;
  };

  const menuActions = {
    onEdit: () => onEdit?.(comment.id),
    onDelete: () => onDelete?.(comment.id),
  };

  return (
    <>
      <Pressable
        onPressIn={handleLongPressStart}
        onTouchMove={handleLongPressMove}
        onPressOut={handleLongPressEnd}
        delayLongPress={LONG_PRESS_DURATION}
        style={({ pressed }) => [
          pressed && styles.pressed,
        ]}
      >
        <View style={[styles.container, isReply && styles.replyContainer]}>
          {/* Left accent bar for replies */}
          {isReply && <View style={[styles.replyBar, { backgroundColor: colors.border }]} />}

          <Avatar user={comment.user} size="small" />

          <View style={styles.body}>
            {/* @displayName */}
            <Text style={[styles.name, { color: colors.text }]} numberOfLines={1}>
              @{(comment.user.displayName || comment.user.username)}
            </Text>

            {/* Comment text with @mention highlighting */}
            <MentionText
              text={comment.text}
              style={{ color: colors.text }}
            />

            {/* Comment image */}
            {comment.image && (
              <Image
                source={{ uri: comment.image }}
                style={[styles.commentImage, { backgroundColor: colors.borderLight }]}
                resizeMode="cover"
              />
            )}

            {/* Pending comments look normal to their author; only a decision is worth flagging. */}
            {isOwner && comment.moderationStatus && comment.moderationStatus !== 'Pending' ? (
              <PostModerationBadge
                status={comment.moderationStatus}
                reason={comment.moderationReason ?? undefined}
                contentType="comment"
                isAuthor={isOwner}
                edgeToEdge
                onAppeal={
                  comment.moderationStatus === 'Rejected' && comment.moderationResultId
                    ? () => onAppeal?.(comment)
                    : undefined
                }
              />
            ) : null}

            {/* Meta row: time · likes · reply */}
            <View style={styles.meta}>
              <Text style={[styles.time, { color: colors.textMuted }]}>{formatTimeAgo(comment.createdAt)}</Text>

              {likeCount > 0 && (
                <>
                  <Text style={[styles.dot, { color: colors.textMuted }]}>·</Text>
                  <Text style={[styles.metaText, { color: colors.textMuted }]}>{likeCount} likes</Text>
                </>
              )}

              {onReply && (
                <>
                  <Text style={[styles.dot, { color: colors.textMuted }]}>·</Text>
                  <TouchableOpacity onPress={() => onReply(comment)}>
                    <Text style={[styles.reply, { color: colors.textMuted }]}>Reply</Text>
                  </TouchableOpacity>
                </>
              )}
            </View>

            {/* Nested replies */}
            {comment.replies && comment.replies.length > 0 && (
              <View style={styles.replies}>
                {comment.replies.map((reply) => (
                  <CommentItem
                    key={reply.id}
                    comment={reply}
                    isReply
                    onReply={onReply}
                    onLike={onLike}
                    onEdit={onEdit}
                    onDelete={onDelete}
                    onAppeal={onAppeal}
                    currentUserId={currentUserId}
                  />
                ))}
              </View>
            )}
          </View>

          {/* Like button */}
          <TouchableOpacity
            style={styles.likeButton}
            onPress={handleLikePress}
            onPressIn={handleLikePressIn}
            onPressOut={handleLikePressOut}
            activeOpacity={1}
          >
            <Animated.View style={heartAnimatedStyle}>
              <Feather
                name="heart"
                size={14}
                color={isLiked ? colors.primary : colors.textMuted}
                fill={isLiked ? colors.primary : 'transparent'}
              />
            </Animated.View>
          </TouchableOpacity>
        </View>
      </Pressable>

      <CommentContextMenu
        visible={menuVisible}
        commentId={comment.id}
        actions={menuActions}
        onClose={() => setMenuVisible(false)}
      />
    </>
  );
};

const styles = StyleSheet.create({
  container: {
    flexDirection: 'row',
    alignItems: 'flex-start',
    paddingVertical: 10,
    paddingHorizontal: 16,
  },
  pressed: {
    opacity: 0.6,
  },
  replyContainer: {
    paddingLeft: 8,
  },
  replyBar: {
    width: 2,
    marginRight: 10,
    borderRadius: 1,
    alignSelf: 'stretch',
  },
  body: {
    flex: 1,
    marginLeft: 10,
  },
  name: {
    fontWeight: '600',
    fontSize: 13,
    marginBottom: 2,
    flexShrink: 1,
  },
  commentImage: {
    width: 200,
    height: 200,
    borderRadius: 12,
    marginTop: 6,
    marginBottom: 6,
  },
  meta: {
    flexDirection: 'row',
    alignItems: 'center',
  },
  time: {
    fontSize: 12,
  },
  dot: {
    fontSize: 12,
    marginHorizontal: 5,
  },
  metaText: {
    fontSize: 12,
  },
  reply: {
    fontSize: 12,
    fontWeight: '600',
    textTransform: 'lowercase',
  },
  replies: {
    marginTop: 4,
  },
  likeButton: {
    padding: 6,
    marginLeft: 4,
    alignSelf: 'flex-start',
  },
});
