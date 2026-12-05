/**
 * StaticPremiumHeader — Premium header với blur effect và dynamic theme support.
 */

import React, { memo, type ReactNode } from 'react';
import {
  View,
  Text,
  Image,
  StyleSheet,
  TouchableOpacity,
  Platform,
  useWindowDimensions,
} from 'react-native';
import { BlurView } from 'expo-blur';
import { Feather } from '@expo/vector-icons';
import { useRouter } from 'expo-router';
import { Avatar } from './Avatar';
import { User } from '../data/mockData';
import { layoutPadding, borderRadius } from '../constants/theme';
import { Typography } from '../constants/typography';
import { useTheme } from '../context/ThemeContext';

// Equal side slots keep the title centered on screen.
const SIDE_SLOT_WIDTH = 88;

interface StaticPremiumHeaderProps {
  /** Screen title */
  title: string;
  /** Show back button */
  showBack?: boolean;
  /** Show avatar instead of back button */
  showAvatar?: boolean;
  /** Avatar user data */
  avatarUser?: User | null;
  /** Right-side action node */
  rightAction?: ReactNode;
  /** Custom back handler */
  onBack?: () => void;
  /** Notification count (shows animated badge if > 0) */
  notificationCount?: number;
  /** Callback when notification icon pressed */
  onNotificationPress?: () => void;
  /** Use blur background (default true) */
  useBlur?: boolean;
  /** Large title style */
  largeTitle?: boolean;
}

export const StaticPremiumHeader = memo(function StaticPremiumHeader({
  title,
  showBack = false,
  showAvatar = false,
  avatarUser = null,
  rightAction,
  onBack,
  notificationCount = 0,
  onNotificationPress,
  useBlur = true,
  largeTitle = false,
}: StaticPremiumHeaderProps) {
  const router = useRouter();
  const { colors, isDark } = useTheme();
  // useWindowDimensions (thay vì Dimensions.get ở module scope) để header luôn
  // chiếm đúng bề ngang khi viewport đổi kích thước (web resize / xoay máy).
  const { width: screenWidth } = useWindowDimensions();

  const handleBack = () => {
    if (onBack) {
      onBack();
    } else {
      router.back();
    }
  };

  const handleAvatarPress = () => {
    router.push('/(tabs)/profile');
  };

  return (
    <View style={[styles.container, { width: screenWidth }]}>
      {/* Blur background */}
      {useBlur ? (
        <BlurView
          intensity={70}
          tint={isDark ? 'dark' : 'light'}
          style={StyleSheet.absoluteFill}
        />
      ) : (
        <View style={[StyleSheet.absoluteFill, { backgroundColor: colors.background }]} />
      )}

      {/* Bottom border */}
      <View style={[styles.bottomBorder, { backgroundColor: colors.border }]} />

      {/* Content */}
      <View style={styles.content}>
        {/* Left slot */}
        <View style={styles.leftSlot}>
          {showBack ? (
            <TouchableOpacity
              onPress={handleBack}
              style={[styles.backButton, { backgroundColor: colors.surfaceElevated }]}
              hitSlop={{ top: 10, bottom: 10, left: 10, right: 10 }}
              activeOpacity={0.7}
            >
              <Feather name="arrow-left" size={20} color={colors.text} />
            </TouchableOpacity>
          ) : showAvatar ? (
            <TouchableOpacity
              onPress={handleAvatarPress}
              hitSlop={{ top: 8, bottom: 8, left: 6, right: 6 }}
              activeOpacity={0.8}
            >
              {avatarUser ? (
                <Avatar user={avatarUser} size="medium" />
              ) : (
                <View style={[styles.avatarPlaceholder, { backgroundColor: colors.borderLight }]} />
              )}
            </TouchableOpacity>
          ) : (
            <Image
              source={require('../assets/images/UITVibesLogo.png')}
              style={styles.logo}
              accessibilityLabel="UITVibes"
            />
          )}
        </View>

        {/* Center: Title */}
        <View style={styles.centerSlot}>
          <Text
            style={[
              largeTitle ? styles.largeTitleText : styles.titleText,
              { color: colors.text },
            ]}
            numberOfLines={1}
          >
            {title}
          </Text>
        </View>

        {/* Right slot */}
        <View style={styles.rightSlot}>
          {rightAction ?? (
            <View style={styles.rightActions}>
              {/* Notification button */}
              {onNotificationPress && (
                <TouchableOpacity
                  onPress={onNotificationPress}
                  style={styles.iconButton}
                  hitSlop={{ top: 10, bottom: 10, left: 8, right: 8 }}
                  activeOpacity={0.7}
                >
                  <Feather name="bell" size={20} color={colors.text} />
                  {notificationCount > 0 && (
                    <View style={styles.badge}>
                      <Text style={styles.badgeText}>
                        {notificationCount > 99 ? '99+' : notificationCount}
                      </Text>
                    </View>
                  )}
                </TouchableOpacity>
              )}

              {/* Message button */}
              <TouchableOpacity
                onPress={() => router.push('/message')}
                style={styles.iconButton}
                hitSlop={{ top: 10, bottom: 10, left: 8, right: 8 }}
                activeOpacity={0.7}
              >
                <Feather name="message-circle" size={20} color={colors.text} />
              </TouchableOpacity>
            </View>
          )}
        </View>
      </View>
    </View>
  );
});

// ─── Compact Header (cho profile, settings) ─────────────────────────────────────

interface CompactHeaderProps {
  title: string;
  showBack?: boolean;
  onBack?: () => void;
  rightAction?: ReactNode;
}

export const CompactHeader = memo(function CompactHeader({
  title,
  showBack = false,
  onBack,
  rightAction,
}: CompactHeaderProps) {
  const router = useRouter();
  const { colors, isDark } = useTheme();
  const { width: screenWidth } = useWindowDimensions();

  const handleBack = () => {
    if (onBack) {
      onBack();
    } else {
      router.back();
    }
  };

  return (
    <View style={[compactStyles.container, { width: screenWidth }]}>
      <View style={compactStyles.content}>
        {/* Left */}
        <View style={compactStyles.leftSlot}>
          {showBack ? (
            <TouchableOpacity
              onPress={handleBack}
              style={[
                compactStyles.backButton,
                {
                  backgroundColor: colors.surfaceElevated,
                  shadowColor: isDark ? '#000000' : '#2D3748',
                },
              ]}
              hitSlop={{ top: 10, bottom: 10, left: 10, right: 10 }}
              activeOpacity={0.7}
            >
              <Feather name="arrow-left" size={20} color={colors.text} />
            </TouchableOpacity>
          ) : (
            <View style={compactStyles.placeholder} />
          )}
        </View>

        {/* Center */}
        <Text
          style={[compactStyles.title, { color: colors.text }]}
          numberOfLines={1}
        >
          {title}
        </Text>

        {/* Right */}
        <View style={compactStyles.rightSlot}>
          {rightAction ?? <View style={compactStyles.placeholder} />}
        </View>
      </View>
    </View>
  );
});

const styles = StyleSheet.create({
  container: {
    paddingTop: Platform.OS === 'ios' ? 8 : 12,
    paddingBottom: 8,
    overflow: 'hidden',
  },
  bottomBorder: {
    position: 'absolute',
    bottom: 0,
    left: 0,
    right: 0,
    height: StyleSheet.hairlineWidth,
    opacity: 0.5,
  },
  content: {
    flexDirection: 'row',
    alignItems: 'center',
    paddingHorizontal: layoutPadding,
    minHeight: 44,
  },
  leftSlot: {
    flexShrink: 0,
    width: SIDE_SLOT_WIDTH,
    alignItems: 'flex-start',
  },
  centerSlot: {
    flex: 1,
    alignItems: 'center',
  },
  rightSlot: {
    flexShrink: 0,
    width: SIDE_SLOT_WIDTH,
    alignItems: 'flex-end',
  },
  titleText: {
    ...Typography.screenTitle,
  },
  largeTitleText: {
    fontSize: 28,
    fontWeight: '800',
    letterSpacing: -0.6,
  },
  backButton: {
    width: 36,
    height: 36,
    borderRadius: borderRadius.sm + 2,
    justifyContent: 'center',
    alignItems: 'center',
    ...Platform.select({
      ios: {
        shadowOffset: { width: 0, height: 1 },
        shadowOpacity: 0.08,
        shadowRadius: 4,
      },
      android: { elevation: 2 },
    }),
  },
  avatarPlaceholder: {
    width: 32,
    height: 32,
    borderRadius: 16,
  },
  logo: {
    width: 40,
    height: 40,
  },
  rightActions: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 4,
  },
  iconButton: {
    width: 40,
    height: 40,
    borderRadius: 20,
    justifyContent: 'center',
    alignItems: 'center',
  },
  badge: {
    position: 'absolute',
    top: 4,
    right: 4,
    minWidth: 16,
    height: 16,
    borderRadius: 8,
    backgroundColor: '#EF4444',
    justifyContent: 'center',
    alignItems: 'center',
    paddingHorizontal: 3,
  },
  badgeText: {
    fontSize: 9,
    fontWeight: '700',
    color: '#FFFFFF',
  },
});

const compactStyles = StyleSheet.create({
  container: {
    paddingTop: Platform.OS === 'ios' ? 4 : 8,
    paddingBottom: 4,
    paddingHorizontal: layoutPadding,
  },
  content: {
    flexDirection: 'row',
    alignItems: 'center',
    minHeight: 44,
  },
  leftSlot: {
    flexShrink: 0,
    width: 40,
    alignItems: 'flex-start',
  },
  title: {
    flex: 1,
    fontSize: 18,
    fontWeight: '700',
    textAlign: 'center',
    letterSpacing: -0.3,
  },
  rightSlot: {
    flexShrink: 0,
    width: 40,
    alignItems: 'flex-end',
  },
  backButton: {
    width: 32,
    height: 32,
    borderRadius: 16,
    justifyContent: 'center',
    alignItems: 'center',
    ...Platform.select({
      ios: {
        shadowOffset: { width: 0, height: 1 },
        shadowOpacity: 0.06,
        shadowRadius: 3,
      },
      android: { elevation: 1 },
    }),
  },
  placeholder: {
    width: 32,
    height: 32,
  },
});
