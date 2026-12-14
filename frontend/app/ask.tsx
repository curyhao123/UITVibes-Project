import React, { useCallback, useMemo, useRef, useState } from "react";
import {
  View,
  Text,
  TextInput,
  ScrollView,
  TouchableOpacity,
  StyleSheet,
  ActivityIndicator,
  KeyboardAvoidingView,
  Platform,
} from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { Feather } from "@expo/vector-icons";
import { Stack, useRouter } from "expo-router";
import { StaticPremiumHeader } from "../components/StaticPremiumHeader";
import { useTheme } from "../context/ThemeContext";
import { layoutPadding, borderRadius, shadows, type ThemeColors } from "../constants/theme";
import { Typography } from "../constants/typography";
import { useThemedStyles } from "../hooks/useThemedStyles";
import { askUITVibes } from "../services/searchService";
import type { BE_AskCitation } from "../services/searchTypes";

const SUGGESTIONS = [
  "When is the final exam schedule?",
  "How much is the student bus fare?",
  "What time does the library close?",
];

export default function AskScreen() {
  const styles = useThemedStyles(createStyles);
  const { colors } = useTheme();
  const router = useRouter();

  const [question, setQuestion] = useState("");
  const [answer, setAnswer] = useState("");
  const [citations, setCitations] = useState<BE_AskCitation[]>([]);
  const [relatedPosts, setRelatedPosts] = useState<BE_AskCitation[]>([]);
  const [found, setFound] = useState(true);
  const [isFallback, setIsFallback] = useState(false);
  const [isAsking, setIsAsking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const abortRef = useRef<AbortController | null>(null);
  const scrollRef = useRef<ScrollView | null>(null);

  const canAsk = useMemo(() => question.trim().length > 0 && !isAsking, [question, isAsking]);

  const runAsk = useCallback(async (text: string) => {
    const trimmed = text.trim();
    if (!trimmed || isAsking) return;

    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;

    setIsAsking(true);
    setError(null);
    setAnswer("");
    setCitations([]);
    setRelatedPosts([]);

    try {
      await askUITVibes(
        trimmed,
        (event) => {
          if (event.event === "meta") {
            setFound(event.data.found);
            setIsFallback(event.data.isFallback);
            setCitations(event.data.citations ?? []);
          } else if (event.event === "delta") {
            setAnswer((prev) => prev + (event.data.text ?? ""));
          } else if (event.event === "related") {
            setRelatedPosts(event.data.posts ?? []);
          } else if (event.event === "error") {
            setError(event.data.message);
          }
        },
        controller.signal,
      );
    } catch (err) {
      if (!controller.signal.aborted) {
        console.warn("[Ask] request failed:", err);
        setError("Couldn't reach the server. Please try again.");
      }
    } finally {
      setIsAsking(false);
      abortRef.current = null;
    }
  }, [isAsking]);

  const handleAsk = useCallback(() => {
    if (!canAsk) return;
    void runAsk(question);
  }, [canAsk, question, runAsk]);

  const handleSuggestion = useCallback((text: string) => {
    setQuestion(text);
    void runAsk(text);
  }, [runAsk]);

  const openCitation = useCallback((citation: BE_AskCitation) => {
    router.push(`/post/${citation.targetId}` as any);
  }, [router]);

  return (
    <SafeAreaView style={[styles.container, { backgroundColor: colors.background }]} edges={["top"]}>
      {/* Tắt native header của Expo — nếu không, header mặc định hiện tên route
          ("ask") sẽ chồng lên StaticPremiumHeader bên dưới. */}
      <Stack.Screen options={{ headerShown: false }} />

      <StaticPremiumHeader title="Ask UITVibes" showBack />

      <KeyboardAvoidingView
        style={styles.flex}
        behavior={Platform.OS === "ios" ? "padding" : undefined}
        keyboardVerticalOffset={Platform.OS === "ios" ? 0 : 20}
      >
        <ScrollView
          ref={scrollRef}
          style={styles.flex}
          contentContainerStyle={styles.scrollContent}
          keyboardShouldPersistTaps="handled"
        >
          {!answer && !isAsking && !error ? (
            <View style={[styles.introBlock, { backgroundColor: colors.surface, borderColor: colors.border }, shadows.md]}>
              <View style={[styles.introIconWrap, { backgroundColor: `${colors.primary}1F` }]}>
                <Feather name="zap" size={32} color={colors.primary} strokeWidth={2} />
              </View>
              <Text style={[styles.introTitle, { color: colors.text }]}>Ask UITVibes</Text>
              <Text style={[styles.introSubtitle, { color: colors.textMuted }]}>
                Your question is answered based on posts from the community.
              </Text>

              <View style={styles.suggestionList}>
                {SUGGESTIONS.map((suggestion) => (
                  <TouchableOpacity
                    key={suggestion}
                    style={[styles.suggestionChip, { backgroundColor: colors.borderLight, borderColor: colors.border }]}
                    onPress={() => handleSuggestion(suggestion)}
                    activeOpacity={0.75}
                  >
                    <Text style={[styles.suggestionText, { color: colors.text }]}>{suggestion}</Text>
                    <Feather name="arrow-up-right" size={15} color={colors.iconMuted} />
                  </TouchableOpacity>
                ))}
              </View>
            </View>
          ) : null}

          {isAsking && !answer ? (
            <View style={styles.loadingBlock}>
              <ActivityIndicator size="small" color={colors.primary} />
              <Text style={[styles.loadingText, { color: colors.textMuted }]}>Searching posts…</Text>
            </View>
          ) : null}

          {answer ? (
            <View style={[styles.answerCard, { backgroundColor: colors.surface, borderColor: colors.border }, shadows.md]}>
              <Text style={[styles.answerText, { color: colors.text }]}>{answer}</Text>

              {citations.length > 0 ? (
                <View style={styles.citationRow}>
                  <Text style={[styles.citationLabel, { color: colors.textMuted }]}>Sources:</Text>
                  {citations.map((citation) => (
                    <TouchableOpacity
                      key={`${citation.targetId}-${citation.chunkIndex}`}
                      style={[styles.citationChip, { backgroundColor: `${colors.primary}1F`, borderColor: `${colors.primary}44` }]}
                      onPress={() => openCitation(citation)}
                      activeOpacity={0.75}
                    >
                      <Text style={[styles.citationChipText, { color: colors.primary }]}>[{citation.index}]</Text>
                    </TouchableOpacity>
                  ))}
                </View>
              ) : null}

              {isFallback ? (
                <Text style={[styles.fallbackNote, { color: colors.textMuted }]}>
                  Couldn&apos;t generate an answer right now — here are related posts instead.
                </Text>
              ) : null}
            </View>
          ) : null}

          {relatedPosts.length > 0 ? (
            <View style={styles.relatedBlock}>
              <Text style={[styles.relatedTitle, { color: colors.text }]}>Related posts</Text>
              {relatedPosts.map((post) => (
                <TouchableOpacity
                  key={`${post.targetId}-${post.chunkIndex}`}
                  style={[styles.relatedCard, { backgroundColor: colors.surface, borderColor: colors.border }]}
                  onPress={() => openCitation(post)}
                  activeOpacity={0.8}
                >
                  <Text style={[styles.relatedContent, { color: colors.text }]} numberOfLines={4}>
                    {post.content}
                  </Text>
                  <Text style={[styles.relatedMeta, { color: colors.textMuted }]}>
                    {post.targetType === 2 ? "Reel" : "Post"} · score {post.score.toFixed(2)}
                  </Text>
                </TouchableOpacity>
              ))}
            </View>
          ) : null}

          {error ? (
            <View style={[styles.errorCard, { backgroundColor: `${colors.error}1A` }]}>
              <Feather name="alert-circle" size={16} color={colors.error} />
              <Text style={[styles.errorText, { color: colors.error }]}>{error}</Text>
            </View>
          ) : null}

          {found === false && !isAsking && answer ? (
            <Text style={[styles.notFoundHint, { color: colors.textMuted }]}>
              No matching content found on UITVibes.
            </Text>
          ) : null}
        </ScrollView>

        <View style={[styles.inputBar, { backgroundColor: colors.background, borderTopColor: colors.border }]}>
          <View style={[styles.inputWrap, { backgroundColor: colors.borderLight }]}>
            <TextInput
              style={[styles.input, { color: colors.text }]}
              placeholder="Ask a question about UITVibes…"
              placeholderTextColor={colors.iconMuted}
              value={question}
              onChangeText={setQuestion}
              multiline
              maxLength={500}
              onSubmitEditing={handleAsk}
              returnKeyType="send"
            />
            {isAsking ? (
              <TouchableOpacity
                style={[styles.sendButton, { backgroundColor: colors.border }]}
                onPress={() => abortRef.current?.abort()}
                activeOpacity={0.75}
              >
                <Feather name="square" size={16} color={colors.text} />
              </TouchableOpacity>
            ) : (
              <TouchableOpacity
                style={[
                  styles.sendButton,
                  { backgroundColor: canAsk ? colors.primary : colors.border },
                ]}
                onPress={handleAsk}
                disabled={!canAsk}
                activeOpacity={0.75}
              >
                <Feather name="arrow-up" size={18} color={colors.text} />
              </TouchableOpacity>
            )}
          </View>
        </View>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

const createStyles = (colors: ThemeColors) => StyleSheet.create({
  container: {
    flex: 1,
  },
  flex: {
    flex: 1,
  },
  scrollContent: {
    paddingHorizontal: layoutPadding,
    paddingTop: 16,
    paddingBottom: 24,
    gap: 12,
  },
  introBlock: {
    alignItems: "center",
    borderRadius: borderRadius.xl,
    borderWidth: StyleSheet.hairlineWidth,
    paddingVertical: 32,
    paddingHorizontal: 18,
    marginTop: 8,
  },
  introIconWrap: {
    width: 64,
    height: 64,
    borderRadius: 32,
    alignItems: "center",
    justifyContent: "center",
  },
  introTitle: {
    ...Typography.body,
    fontSize: 20,
    fontWeight: "800",
    marginTop: 14,
    letterSpacing: -0.4,
  },
  introSubtitle: {
    ...Typography.body,
    fontSize: 14,
    textAlign: "center",
    marginTop: 8,
    lineHeight: 20,
    paddingHorizontal: 12,
  },
  suggestionList: {
    width: "100%",
    marginTop: 20,
    gap: 8,
  },
  suggestionChip: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    borderWidth: StyleSheet.hairlineWidth,
    borderRadius: borderRadius.md,
    paddingHorizontal: 14,
    paddingVertical: 12,
  },
  suggestionText: {
    ...Typography.body,
    fontSize: 14,
    flex: 1,
    marginRight: 8,
  },
  loadingBlock: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "center",
    paddingVertical: 28,
    gap: 10,
  },
  loadingText: {
    ...Typography.body,
    fontSize: 14,
  },
  answerCard: {
    borderWidth: StyleSheet.hairlineWidth,
    borderRadius: borderRadius.lg,
    padding: 16,
  },
  answerText: {
    ...Typography.body,
    fontSize: 15,
    lineHeight: 23,
  },
  citationRow: {
    flexDirection: "row",
    alignItems: "center",
    flexWrap: "wrap",
    marginTop: 12,
    gap: 6,
  },
  citationLabel: {
    ...Typography.body,
    fontSize: 12,
    marginRight: 2,
  },
  citationChip: {
    paddingHorizontal: 10,
    paddingVertical: 4,
    borderRadius: borderRadius.full,
    borderWidth: StyleSheet.hairlineWidth,
  },
  citationChipText: {
    fontSize: 12,
    fontWeight: "700",
  },
  fallbackNote: {
    ...Typography.body,
    fontSize: 12,
    marginTop: 10,
    lineHeight: 17,
  },
  relatedBlock: {
    gap: 8,
  },
  relatedTitle: {
    ...Typography.body,
    fontSize: 15,
    fontWeight: "700",
    marginBottom: 2,
  },
  relatedCard: {
    borderWidth: StyleSheet.hairlineWidth,
    borderRadius: borderRadius.md,
    padding: 12,
  },
  relatedContent: {
    ...Typography.body,
    fontSize: 14,
    lineHeight: 20,
  },
  relatedMeta: {
    ...Typography.body,
    fontSize: 12,
    marginTop: 6,
  },
  errorCard: {
    flexDirection: "row",
    alignItems: "center",
    borderRadius: borderRadius.md,
    padding: 12,
    gap: 8,
  },
  errorText: {
    ...Typography.body,
    fontSize: 13,
    flex: 1,
  },
  notFoundHint: {
    ...Typography.body,
    fontSize: 13,
    textAlign: "center",
    marginTop: 4,
  },
  inputBar: {
    paddingHorizontal: layoutPadding,
    paddingTop: 10,
    paddingBottom: 18,
    borderTopWidth: StyleSheet.hairlineWidth,
  },
  inputWrap: {
    flexDirection: "row",
    alignItems: "flex-end",
    borderRadius: borderRadius.full,
    paddingLeft: 14,
    paddingRight: 5,
    paddingVertical: 5,
  },
  input: {
    ...Typography.body,
    flex: 1,
    fontSize: 15,
    maxHeight: 110,
    paddingVertical: 8,
    paddingRight: 8,
  },
  sendButton: {
    width: 36,
    height: 36,
    borderRadius: 18,
    alignItems: "center",
    justifyContent: "center",
  },
});
