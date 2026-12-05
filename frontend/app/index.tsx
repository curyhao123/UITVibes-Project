import { Redirect, Stack } from 'expo-router';

export default function RootIndex() {
  // Tắt native header — màn hình này chỉ redirect sang login, không hiển thị nội dung.
  return (
    <>
      <Stack.Screen options={{ headerShown: false }} />
      <Redirect href="/auth/login" />
    </>
  );
}
