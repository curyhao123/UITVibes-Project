import React, { useEffect, useState } from 'react';
import Svg, { Circle, Defs, Ellipse, Path, RadialGradient, Stop } from 'react-native-svg';

interface OrangeMascotProps {
  size?: number;
  blink?: boolean;
  happy?: boolean;
}

const BLINK_EVERY_MS = 3800;
const BLINK_FOR_MS = 140;

export function OrangeMascot({ size = 56, blink = true, happy = false }: OrangeMascotProps) {
  const [eyesClosed, setEyesClosed] = useState(false);

  useEffect(() => {
    if (!blink) return;
    let reopen: ReturnType<typeof setTimeout> | undefined;
    const timer = setInterval(() => {
      setEyesClosed(true);
      reopen = setTimeout(() => setEyesClosed(false), BLINK_FOR_MS);
    }, BLINK_EVERY_MS);
    return () => {
      clearInterval(timer);
      if (reopen) clearTimeout(reopen);
    };
  }, [blink]);

  const eyeRy = eyesClosed ? 0.8 : 7;

  return (
    <Svg width={size} height={size} viewBox="0 0 100 100">
      <Defs>
        <RadialGradient id="orangeBody" cx="38%" cy="35%" r="70%">
          <Stop offset="0" stopColor="#FFB45C" />
          <Stop offset="0.6" stopColor="#FF8C2A" />
          <Stop offset="1" stopColor="#E86A12" />
        </RadialGradient>
      </Defs>

      <Ellipse cx="50" cy="94" rx="26" ry="4" fill="#000000" opacity={0.12} />
      <Circle cx="50" cy="56" r="36" fill="url(#orangeBody)" />
      <Ellipse cx="37" cy="38" rx="9" ry="5" fill="#FFFFFF" opacity={0.35} transform="rotate(-25 37 38)" />

      <Path d="M48.5 22 L51.5 22 L54.5 10 L51.8 9.4 Z" fill="#7A4A1E" />
      <Path d="M53 14 C60 6 72 7 76 12 C70 19 59 20 53 14 Z" fill="#4CAF50" />
      <Path d="M54 14 C61 11.5 67 11.5 73 12 C67 13 61 13.5 54 14 Z" fill="#2E7D32" />

      {happy ? (
        <>
          <Path d="M31 57 Q38 46 45 57 Q38 51 31 57 Z" fill="#2B1B10" />
          <Path d="M55 57 Q62 46 69 57 Q62 51 55 57 Z" fill="#2B1B10" />
        </>
      ) : (
        <>
          <Ellipse cx="38" cy="54" rx="6" ry={eyeRy} fill="#2B1B10" />
          <Ellipse cx="62" cy="54" rx="6" ry={eyeRy} fill="#2B1B10" />
        </>
      )}
      {!happy && !eyesClosed ? (
        <>
          <Circle cx="40" cy="51" r="2" fill="#FFFFFF" />
          <Circle cx="64" cy="51" r="2" fill="#FFFFFF" />
        </>
      ) : null}

      <Ellipse cx="29" cy="66" rx="5" ry="3" fill="#FF5E5E" opacity={0.35} />
      <Ellipse cx="71" cy="66" rx="5" ry="3" fill="#FF5E5E" opacity={0.35} />
      <Path d="M43 67 Q50 76 57 67 Q50 71.5 43 67 Z" fill="#2B1B10" />
    </Svg>
  );
}
