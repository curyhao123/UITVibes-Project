import { DarkTheme, DefaultTheme, ThemeProvider } from 'expo-router';
import { Stack, useRouter, useSegments } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { GestureHandlerRootView } from 'react-native-gesture-handler';
import 'react-native-reanimated';
import { useEffect } from 'react';

import { AppProvider, useApp } from '@/context/AppContext';
import { AppThemeProvider, useTheme } from '@/context/ThemeContext';
import { LightThemeColors, DarkThemeColors } from '@/constants/theme';
import { ToastProvider } from '@/components/EnhancedToast';
import { InAppNotificationToast } from '@/components/InAppNotificationToast';

export const unstable_settings = {
  anchor: '(tabs)',
};

const customLightTheme = {
  ...DefaultTheme,
  colors: {
    ...DefaultTheme.colors,
    background: LightThemeColors.background,
    card: LightThemeColors.surface,
    text: LightThemeColors.text,
    border: LightThemeColors.border,
    primary: LightThemeColors.primary,
  },
};

const customDarkTheme = {
  ...DarkTheme,
  colors: {
    ...DarkTheme.colors,
    background: DarkThemeColors.background,
    card: DarkThemeColors.surface,
    text: DarkThemeColors.text,
    border: DarkThemeColors.border,
    primary: DarkThemeColors.primary,
  },
};

function AuthGuard() {
  const router = useRouter();
  const segments = useSegments();
  const { isAuthenticated, isLoading, isNewUser, currentUser } = useApp();

  useEffect(() => {
    if (isLoading) return;

    const inAuthGroup = segments[0] === 'auth';
    const inAdminGroup = segments[0] === 'admin';

    // Chưa đăng nhập → login
    if (!isAuthenticated && !inAuthGroup) {
      router.replace('/auth/login');
      return;
    }

    // Onboarding pages are the only auth screens a new user may reach.
    // Once onboarding is finished (isNewUser=false), leave the auth group —
    // otherwise router.replace('/(tabs)/home') from the last onboarding step is
    // immediately undone and the user stays stuck in the auth group.
    const ONBOARDING_ROUTES = [
      'auth/onboarding-fullname',
      'auth/onboarding-username',
      'auth/onboarding-avatar-bio',
      'auth/onboarding-find-friends',
    ];
    const onOnboardingRoute = ONBOARDING_ROUTES.includes(String(segments[0]));

    // A logged-in user who never started onboarding must not be left on login/register.
    if (isAuthenticated && !isNewUser && inAuthGroup && !onOnboardingRoute) {
      if (currentUser?.role === 'Admin') {
        router.replace('/admin/dashboard');
      } else {
        router.replace('/(tabs)/home');
      }
      return;
    }

    // Already on home → if Admin, redirect to admin dashboard
    const inTabsGroup = segments[0] === '(tabs)';
    if (isAuthenticated && inTabsGroup && currentUser?.role === 'Admin') {
      router.replace('/admin/dashboard');
      return;
    }

    // On admin route but not Admin → home
    if (inAdminGroup && currentUser?.role !== 'Admin') {
      router.replace('/(tabs)/home');
    }
  }, [isAuthenticated, isLoading, segments, router, currentUser, isNewUser]);

  return null;
}

function AppLayoutInner() {
  const { isDark, colors } = useTheme();

  return (
    <ThemeProvider value={isDark ? customDarkTheme : customLightTheme}>
      <AppProvider>
        <ToastProvider>
          <AuthGuard />
          <Stack
            screenOptions={{
              contentStyle: { backgroundColor: colors.background },
              animation: 'fade',
              animationDuration: 200,
            }}
          >
            <Stack.Screen name="(tabs)" options={{ headerShown: false }} />
            <Stack.Screen
              name="post/[id]"
              options={{
                headerShown: false,
                animation: 'slide_from_right',
                animationDuration: 280,
                gestureEnabled: true,
                fullScreenGestureEnabled: true,
              }}
            />
            <Stack.Screen name="message" options={{ headerShown: false }} />
            <Stack.Screen name="ask" options={{ headerShown: false }} />
            <Stack.Screen name="profile/[id]" options={{ headerShown: false }} />
            <Stack.Screen name="story/create" options={{ headerShown: false }} />
            <Stack.Screen name="story/[id]" options={{ headerShown: false, presentation: 'fullScreenModal' }} />
            <Stack.Screen name="notifications" options={{ headerShown: false }} />
            <Stack.Screen name="settings" options={{ headerShown: false }} />
            <Stack.Screen name="change-password" options={{ headerShown: false }} />
            <Stack.Screen name="change-password/verify" options={{ headerShown: false }} />
            <Stack.Screen name="blocked-accounts" options={{ headerShown: false }} />
            <Stack.Screen name="help" options={{ headerShown: false }} />
            <Stack.Screen name="terms" options={{ headerShown: false }} />
            <Stack.Screen name="privacy" options={{ headerShown: false }} />
            <Stack.Screen name="followers/[userId]" options={{ headerShown: false }} />
            <Stack.Screen name="auth/login" options={{ headerShown: false }} />
            <Stack.Screen name="auth/register" options={{ headerShown: false }} />
            <Stack.Screen name="auth/email-verification" options={{ headerShown: false }} />
            <Stack.Screen name="auth/google-callback" options={{ headerShown: false }} />
            <Stack.Screen name="auth/onboarding-fullname" options={{ headerShown: false }} />
            <Stack.Screen name="auth/onboarding-username" options={{ headerShown: false }} />
            <Stack.Screen name="auth/onboarding-avatar-bio" options={{ headerShown: false }} />
            <Stack.Screen name="auth/onboarding-find-friends" options={{ headerShown: false }} />
            <Stack.Screen name="admin" options={{ headerShown: false }} />
            <Stack.Screen name="admin/dashboard" options={{ headerShown: false }} />
            <Stack.Screen name="admin/users" options={{ headerShown: false }} />
            <Stack.Screen name="admin/reports" options={{ headerShown: false }} />
          </Stack>
          <StatusBar style={isDark ? 'light' : 'dark'} />
          {/* In-app notification banner (Instagram-style) — subscribes to SignalR */}
          <InAppNotificationToast />
        </ToastProvider>
      </AppProvider>
    </ThemeProvider>
  );
}

export default function RootLayout() {
  return (
    <GestureHandlerRootView style={{ flex: 1 }}>
      <AppThemeProvider>
        <AppLayoutInner />
      </AppThemeProvider>
    </GestureHandlerRootView>
  );
}
