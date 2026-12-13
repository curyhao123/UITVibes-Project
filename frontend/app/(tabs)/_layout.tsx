import { Tabs, useSegments } from 'expo-router';
import React from 'react';
import { View, StyleSheet, Platform } from 'react-native';
import { Feather } from '@expo/vector-icons';
import { type ThemeColors } from '../../constants/theme';
import { ModernTabBar } from '../../components/ModernTabBar';
import { AskAssistant } from '../../components/ask/AskAssistant';
import { useThemedStyles } from '../../hooks/useThemedStyles';

/**
 * Bottom tabs — Home, Search, Create, Reels, Profile.
 *
 * All icon sizes use 23px stroke weight for consistency.
 * Labels are intentionally hidden: icon-only feels more premium on a floating bar.
 * The floating capsule is rendered entirely by ModernTabBar.
 */
const TAB_ICON_SIZE = 23;
const CREATE_ICON_SIZE = 26;
const HIDE_ASK_ON = new Set(['reels', 'create']);

export default function TabLayout() {
  const styles = useThemedStyles(createStyles);
  const segments = useSegments() as string[];
  const showAsk = !HIDE_ASK_ON.has(segments[segments.length - 1] ?? '');
  return (
    <View style={styles.root}>
      <Tabs
         
        tabBar={(props: any) => <ModernTabBar {...props} />}
        screenOptions={{
          headerShown: false,
          tabBarShowLabel: false,
          tabBarStyle: {
            // Hide the default bottom-tabs bar — ModernTabBar replaces it completely
            display: 'none',
          },
          tabBarLabelStyle: {
            display: 'none',
          },
          tabBarItemStyle: {
            display: 'none',
          },
          tabBarIconStyle: {
            display: 'none',
          },
        }}
      >
        <Tabs.Screen
          name="home"
          options={{
            title: 'Home',
            tabBarIcon: ({ color }) => (
              <Feather name="home" size={TAB_ICON_SIZE} color={color} strokeWidth={2} />
            ),
          }}
        />
        <Tabs.Screen
          name="search"
          options={{
            title: 'Search',
            tabBarIcon: ({ color }) => (
              <Feather name="search" size={TAB_ICON_SIZE} color={color} strokeWidth={2} />
            ),
          }}
        />
        <Tabs.Screen
          name="create"
          options={{
            title: 'Create',
            tabBarIcon: () => (
              <View style={styles.createIconWrap}>
                <Feather
                  name="plus"
                  size={CREATE_ICON_SIZE}
                  color="#FFFFFF"
                  strokeWidth={2.4}
                />
              </View>
            ),
          }}
        />
        <Tabs.Screen
          name="reels"
          options={{
            title: 'Reels',
            tabBarIcon: ({ color }) => (
              <Feather name="film" size={TAB_ICON_SIZE} color={color} strokeWidth={2} />
            ),
          }}
        />
        <Tabs.Screen
          name="profile"
          options={{
            title: 'Profile',
            tabBarIcon: ({ color }) => (
              <Feather name="user" size={TAB_ICON_SIZE} color={color} strokeWidth={2} />
            ),
          }}
        />
      </Tabs>
      <AskAssistant visible={showAsk} />
    </View>
  );
}

const createStyles = (colors: ThemeColors) => StyleSheet.create({
  root: {
    flex: 1,
  },
  createIconWrap: {
    width: 46,
    height: 46,
    borderRadius: 23,
    backgroundColor: colors.primary,
    justifyContent: 'center',
    alignItems: 'center',
    marginTop: -10,
    ...Platform.select({
      ios: {
        shadowColor: colors.primaryDark,
        shadowOffset: { width: 0, height: 4 },
        shadowOpacity: 0.36,
        shadowRadius: 8,
      },
      android: { elevation: 8 },
    }),
  },
});
