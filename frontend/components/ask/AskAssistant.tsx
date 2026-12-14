import { Feather } from '@expo/vector-icons';
import { useRouter } from 'expo-router';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  ActivityIndicator,
  KeyboardAvoidingView,
  Modal,
  Platform,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  TouchableOpacity,
  View,
} from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { borderRadius, shadows, type ThemeColors } from '../../constants/theme';
import { Typography } from '../../constants/typography';
import { useTheme } from '../../context/ThemeContext';
import { useThemedStyles } from '../../hooks/useThemedStyles';
import { askUITVibes } from '../../services/searchService';
import type { BE_AskCitation } from '../../services/searchTypes';
import { TAB_BAR_BOTTOM_OFFSET } from '../ModernTabBar';
import { MascotFab } from './MascotFab';
import { OrangeMascot } from './OrangeMascot';

interface ChatMessage {
  id: string;
  role: 'user' | 'assistant';
  text: string;
  citations: BE_AskCitation[];
  relatedPosts: BE_AskCitation[];
  isStreaming: boolean;
  isFallback: boolean;
  error?: string;
}

interface AskAssistantProps {
  visible: boolean;
}

const SUGGESTIONS = [
  'When is the final exam schedule?',
  'How much is the student bus fare?',
  'What time does the library close?',
];

const NOT_FOUND_TEXT = 'No matching content found on UITVibes.';

let messageSeq = 0;
const nextId = () => `ask-${Date.now()}-${messageSeq++}`;

export function AskAssistant({ visible }: AskAssistantProps) {
  const styles = useThemedStyles(createStyles);
  const { colors } = useTheme();
  const router = useRouter();
  const insets = useSafeAreaInsets();

  const [open, setOpen] = useState(false);
  const [input, setInput] = useState('');
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [isAsking, setIsAsking] = useState(false);

  const abortRef = useRef<AbortController | null>(null);
  const scrollRef = useRef<ScrollView | null>(null);

  useEffect(() => () => abortRef.current?.abort(), []);

  const patchMessage = useCallback((id: string, patch: (m: ChatMessage) => Partial<ChatMessage>) => {
    setMessages((prev) => prev.map((m) => (m.id === id ? { ...m, ...patch(m) } : m)));
  }, []);

  const send = useCallback(
    async (raw: string) => {
      const question = raw.trim();
      if (!question || isAsking) return;

      const assistantId = nextId();
      setInput('');
      setIsAsking(true);
      setMessages((prev) => [
        ...prev,
        {
          id: nextId(),
          role: 'user',
          text: question,
          citations: [],
          relatedPosts: [],
          isStreaming: false,
          isFallback: false,
        },
        {
          id: assistantId,
          role: 'assistant',
          text: '',
          citations: [],
          relatedPosts: [],
          isStreaming: true,
          isFallback: false,
        },
      ]);

      const controller = new AbortController();
      abortRef.current = controller;
      let found = true;

      try {
        await askUITVibes(
          question,
          (event) => {
            if (event.event === 'meta') {
              found = event.data.found;
              patchMessage(assistantId, () => ({
                citations: event.data.citations ?? [],
                isFallback: event.data.isFallback,
              }));
            } else if (event.event === 'delta') {
              patchMessage(assistantId, (m) => ({
                text: m.text + (event.data.text ?? ''),
              }));
            } else if (event.event === 'related') {
              patchMessage(assistantId, () => ({
                relatedPosts: event.data.posts ?? [],
              }));
            } else if (event.event === 'error') {
              patchMessage(assistantId, () => ({ error: event.data.message }));
            }
          },
          controller.signal,
        );
      } catch (err) {
        if (!controller.signal.aborted) {
          console.warn('[AskAssistant] request failed:', err);
          patchMessage(assistantId, () => ({
            error: 'Couldn\'t reach the server. Please try again.',
          }));
        }
      } finally {
        patchMessage(assistantId, (m) => ({
          isStreaming: false,
          text: m.text || (!found && !m.error && m.relatedPosts.length === 0 ? NOT_FOUND_TEXT : m.text),
        }));
        setIsAsking(false);
        abortRef.current = null;
      }
    },
    [isAsking, patchMessage],
  );

  const openSheet = useCallback(() => setOpen(true), []);

  const openPost = useCallback(
    (citation: BE_AskCitation) => {
      setOpen(false);
      router.push(`/post/${citation.targetId}` as any);
    },
    [router],
  );

  const clearChat = useCallback(() => {
    abortRef.current?.abort();
    setMessages([]);
  }, []);

  const canSend = input.trim().length > 0 && !isAsking;

  return (
    <>
      {visible && !open ? (
        <MascotFab onOpen={openSheet} style={[styles.fab, { bottom: TAB_BAR_BOTTOM_OFFSET + insets.bottom + 16 }]} />
      ) : null}

      <Modal visible={open} animationType="slide" transparent onRequestClose={() => setOpen(false)}>
        <Pressable style={styles.backdrop} onPress={() => setOpen(false)} />
        <KeyboardAvoidingView
          behavior={Platform.OS === 'ios' ? 'padding' : 'height'}
          style={styles.sheetWrap}
          pointerEvents="box-none"
        >
          <View style={[styles.sheet, { paddingBottom: insets.bottom + 8 }, shadows.md]}>
            <View style={styles.header}>
              <OrangeMascot size={36} blink={false} />
              <View style={styles.headerTextWrap}>
                <Text style={styles.headerTitle}>Ask UITVibes</Text>
                <Text style={styles.headerSubtitle}>Answers based on community posts</Text>
              </View>
              {messages.length > 0 ? (
                <TouchableOpacity onPress={clearChat} hitSlop={10} style={styles.headerButton}>
                  <Feather name="refresh-ccw" size={18} color={colors.textMuted} />
                </TouchableOpacity>
              ) : null}
              <TouchableOpacity onPress={() => setOpen(false)} hitSlop={10} style={styles.headerButton}>
                <Feather name="x" size={20} color={colors.text} />
              </TouchableOpacity>
            </View>

            <ScrollView
              ref={scrollRef}
              style={styles.messages}
              contentContainerStyle={styles.messagesContent}
              keyboardShouldPersistTaps="handled"
              onContentSizeChange={() => scrollRef.current?.scrollToEnd({ animated: true })}
            >
              {messages.length === 0 ? (
                <View style={styles.intro}>
                  <View style={styles.introMascot}>
                    <OrangeMascot size={84} />
                  </View>
                  <Text style={styles.introText}>
                    Hi! What would you like to know about UIT? I&apos;ll search the posts and answer with sources.
                  </Text>
                  {SUGGESTIONS.map((s) => (
                    <TouchableOpacity
                      key={s}
                      style={styles.suggestion}
                      onPress={() => void send(s)}
                      activeOpacity={0.75}
                    >
                      <Text style={styles.suggestionText}>{s}</Text>
                      <Feather name="arrow-up-right" size={14} color={colors.iconMuted} />
                    </TouchableOpacity>
                  ))}
                </View>
              ) : null}

              {messages.map((m) =>
                m.role === 'user' ? (
                  <View key={m.id} style={[styles.bubble, styles.userBubble]}>
                    <Text style={styles.userText}>{m.text}</Text>
                  </View>
                ) : (
                  <View key={m.id} style={[styles.bubble, styles.botBubble]}>
                    {m.isStreaming && !m.text ? (
                      <View style={styles.typing}>
                        <ActivityIndicator size="small" color={colors.primary} />
                        <Text style={styles.mutedText}>Searching posts…</Text>
                      </View>
                    ) : null}
                    {m.text ? <Text style={styles.botText}>{m.text}</Text> : null}

                    {m.citations.length > 0 && !m.isStreaming ? (
                      <View style={styles.citationRow}>
                        <Text style={styles.mutedText}>Sources:</Text>
                        {m.citations.map((c) => (
                          <TouchableOpacity
                            key={`${c.targetId}-${c.chunkIndex}`}
                            style={[styles.citationChip, { backgroundColor: `${colors.primary}1F`, borderColor: `${colors.primary}44` }]}
                            onPress={() => openPost(c)}
                          >
                            <Text style={styles.citationText}>[{c.index}]</Text>
                          </TouchableOpacity>
                        ))}
                      </View>
                    ) : null}

                    {m.isFallback && m.relatedPosts.length > 0 ? (
                      <Text style={styles.mutedText}>
                        Couldn&apos;t generate an answer right now, here are related posts:
                      </Text>
                    ) : null}
                    {m.relatedPosts.map((p) => (
                      <TouchableOpacity
                        key={`${p.targetId}-${p.chunkIndex}`}
                        style={styles.relatedCard}
                        onPress={() => openPost(p)}
                        activeOpacity={0.8}
                      >
                        <Text style={styles.relatedText} numberOfLines={3}>
                          {p.content}
                        </Text>
                      </TouchableOpacity>
                    ))}

                    {m.error ? (
                      <View style={styles.errorRow}>
                        <Feather name="alert-circle" size={14} color={colors.error} />
                        <Text style={styles.errorText}>{m.error}</Text>
                      </View>
                    ) : null}
                  </View>
                ),
              )}
            </ScrollView>

            <View style={styles.inputRow}>
              <TextInput
                style={styles.input}
                placeholder="Ask something about UIT…"
                placeholderTextColor={colors.iconMuted}
                value={input}
                onChangeText={setInput}
                multiline
                maxLength={500}
              />
              {isAsking ? (
                <TouchableOpacity
                  style={[styles.sendButton, styles.stopButton]}
                  onPress={() => abortRef.current?.abort()}
                >
                  <Feather name="square" size={14} color={colors.text} />
                </TouchableOpacity>
              ) : (
                <TouchableOpacity
                  style={[styles.sendButton, !canSend && styles.sendDisabled]}
                  onPress={() => void send(input)}
                  disabled={!canSend}
                >
                  <Feather name="arrow-up" size={18} color="#FFFFFF" />
                </TouchableOpacity>
              )}
            </View>
          </View>
        </KeyboardAvoidingView>
      </Modal>
    </>
  );
}

const createStyles = (colors: ThemeColors) =>
  StyleSheet.create({
    fab: {
      right: 12,
    },
    backdrop: {
      ...StyleSheet.absoluteFill,
      backgroundColor: 'rgba(0,0,0,0.4)',
    },
    sheetWrap: {
      flex: 1,
      justifyContent: 'flex-end',
    },
    sheet: {
      height: '78%',
      backgroundColor: colors.background,
      borderTopLeftRadius: borderRadius.xl,
      borderTopRightRadius: borderRadius.xl,
      overflow: 'hidden',
    },
    header: {
      flexDirection: 'row',
      alignItems: 'center',
      paddingHorizontal: 16,
      paddingVertical: 14,
      borderBottomWidth: StyleSheet.hairlineWidth,
      borderBottomColor: colors.border,
      gap: 10,
    },
    headerTextWrap: {
      flex: 1,
    },
    headerTitle: {
      ...Typography.body,
      fontWeight: '700',
      color: colors.text,
    },
    headerSubtitle: {
      ...Typography.caption,
      color: colors.textMuted,
    },
    headerButton: {
      padding: 4,
    },
    messages: {
      flex: 1,
    },
    messagesContent: {
      padding: 16,
      gap: 10,
    },
    intro: {
      gap: 8,
    },
    introMascot: {
      alignItems: 'center',
      marginBottom: 4,
    },
    introText: {
      ...Typography.body,
      color: colors.textSecondary,
      marginBottom: 4,
    },
    suggestion: {
      flexDirection: 'row',
      alignItems: 'center',
      justifyContent: 'space-between',
      paddingHorizontal: 14,
      paddingVertical: 11,
      borderRadius: 14,
      borderWidth: StyleSheet.hairlineWidth,
      borderColor: colors.border,
      backgroundColor: colors.surface,
    },
    suggestionText: {
      ...Typography.body,
      color: colors.text,
      flex: 1,
    },
    bubble: {
      maxWidth: '88%',
      borderRadius: 18,
      paddingHorizontal: 14,
      paddingVertical: 10,
      gap: 8,
    },
    userBubble: {
      alignSelf: 'flex-end',
      backgroundColor: colors.primary,
      borderBottomRightRadius: 6,
    },
    botBubble: {
      alignSelf: 'flex-start',
      backgroundColor: colors.surface,
      borderWidth: StyleSheet.hairlineWidth,
      borderColor: colors.border,
      borderBottomLeftRadius: 6,
    },
    userText: {
      ...Typography.body,
      color: '#FFFFFF',
    },
    botText: {
      ...Typography.body,
      color: colors.text,
      lineHeight: 21,
    },
    mutedText: {
      ...Typography.caption,
      color: colors.textMuted,
    },
    typing: {
      flexDirection: 'row',
      alignItems: 'center',
      gap: 8,
    },
    citationRow: {
      flexDirection: 'row',
      flexWrap: 'wrap',
      alignItems: 'center',
      gap: 6,
    },
    citationChip: {
      paddingHorizontal: 9,
      paddingVertical: 4,
      borderRadius: borderRadius.full,
      borderWidth: StyleSheet.hairlineWidth,
    },
    citationText: {
      ...Typography.caption,
      fontWeight: '700',
      color: colors.primary,
    },
    relatedCard: {
      padding: 10,
      borderRadius: borderRadius.md,
      backgroundColor: colors.borderLight,
    },
    relatedText: {
      ...Typography.caption,
      color: colors.text,
    },
    errorRow: {
      flexDirection: 'row',
      alignItems: 'center',
      gap: 6,
    },
    errorText: {
      ...Typography.caption,
      color: colors.error,
      flex: 1,
    },
    inputRow: {
      flexDirection: 'row',
      alignItems: 'flex-end',
      gap: 8,
      paddingHorizontal: 12,
      paddingTop: 10,
      borderTopWidth: StyleSheet.hairlineWidth,
      borderTopColor: colors.border,
    },
    input: {
      ...Typography.body,
      flex: 1,
      maxHeight: 110,
      minHeight: 42,
      paddingHorizontal: 14,
      paddingTop: 11,
      paddingBottom: 11,
      borderRadius: 21,
      backgroundColor: colors.borderLight,
      color: colors.text,
    },
    sendButton: {
      width: 42,
      height: 42,
      borderRadius: 21,
      backgroundColor: colors.primary,
      justifyContent: 'center',
      alignItems: 'center',
    },
    sendDisabled: {
      backgroundColor: colors.border,
    },
    stopButton: {
      backgroundColor: colors.border,
    },
  });
