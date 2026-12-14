import * as Haptics from 'expo-haptics';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Animated, Easing, Pressable, StyleSheet, type StyleProp, type ViewStyle } from 'react-native';
import { OrangeMascot } from './OrangeMascot';

interface MascotFabProps {
  onOpen: () => void;
  style?: StyleProp<ViewStyle>;
}

const SIZE = 64;

export function MascotFab({ onOpen, style }: MascotFabProps) {
  const float = useRef(new Animated.Value(0)).current;
  const jump = useRef(new Animated.Value(0)).current;
  const squashX = useRef(new Animated.Value(1)).current;
  const squashY = useRef(new Animated.Value(1)).current;
  const tilt = useRef(new Animated.Value(0)).current;
  const [happy, setHappy] = useState(false);
  const busy = useRef(false);

  useEffect(() => {
    const loop = Animated.loop(
      Animated.sequence([
        Animated.timing(float, { toValue: -4, duration: 1400, easing: Easing.inOut(Easing.sin), useNativeDriver: true }),
        Animated.timing(float, { toValue: 0, duration: 1400, easing: Easing.inOut(Easing.sin), useNativeDriver: true }),
      ]),
    );
    loop.start();
    return () => loop.stop();
  }, [float]);

  const squash = useCallback(
    (x: number, y: number, duration: number) =>
      Animated.parallel([
        Animated.timing(squashX, { toValue: x, duration, useNativeDriver: true }),
        Animated.timing(squashY, { toValue: y, duration, useNativeDriver: true }),
      ]),
    [squashX, squashY],
  );

  const handlePressIn = useCallback(() => {
    if (busy.current) return;
    squash(1.12, 0.86, 90).start();
  }, [squash]);

  // Restores shape if the finger slides off without completing the press.
  const handlePressOut = useCallback(() => {
    if (busy.current) return;
    squash(1, 1, 120).start();
  }, [squash]);

  const handlePress = useCallback(() => {
    if (busy.current) return;
    busy.current = true;
    setHappy(true);
    void Haptics.impactAsync(Haptics.ImpactFeedbackStyle.Medium);

    Animated.parallel([
      Animated.sequence([
        Animated.parallel([
          Animated.timing(jump, { toValue: -26, duration: 170, easing: Easing.out(Easing.quad), useNativeDriver: true }),
          squash(0.9, 1.14, 170),
        ]),
        Animated.parallel([
          Animated.timing(jump, { toValue: 0, duration: 170, easing: Easing.in(Easing.quad), useNativeDriver: true }),
          squash(1, 1, 170),
        ]),
        squash(1.15, 0.85, 70),
        Animated.parallel([
          Animated.spring(squashX, { toValue: 1, friction: 3, tension: 180, useNativeDriver: true }),
          Animated.spring(squashY, { toValue: 1, friction: 3, tension: 180, useNativeDriver: true }),
        ]),
      ]),
      Animated.sequence([
        Animated.timing(tilt, { toValue: -1, duration: 90, useNativeDriver: true }),
        Animated.timing(tilt, { toValue: 1, duration: 120, useNativeDriver: true }),
        Animated.timing(tilt, { toValue: -0.5, duration: 110, useNativeDriver: true }),
        Animated.timing(tilt, { toValue: 0, duration: 100, useNativeDriver: true }),
      ]),
    ]).start(() => {
      busy.current = false;
      setHappy(false);
      onOpen();
    });
  }, [jump, onOpen, squash, squashX, squashY, tilt]);

  const rotate = tilt.interpolate({ inputRange: [-1, 1], outputRange: ['-14deg', '14deg'] });

  return (
    <Pressable
      style={[styles.hitArea, style]}
      onPressIn={handlePressIn}
      onPressOut={handlePressOut}
      onPress={handlePress}
      accessibilityRole="button"
      accessibilityLabel="Ask UITVibes AI"
    >
      <Animated.View
        style={{
          transform: [
            { translateY: Animated.add(float, jump) },
            { rotate },
            { scaleX: squashX },
            { scaleY: squashY },
          ],
        }}
      >
        <OrangeMascot size={SIZE} happy={happy} />
      </Animated.View>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  hitArea: {
    position: 'absolute',
    width: SIZE,
    height: SIZE,
    justifyContent: 'center',
    alignItems: 'center',
  },
});
