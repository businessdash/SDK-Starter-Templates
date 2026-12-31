import { useState } from 'react'
import { FlatList, Pressable, StyleSheet, Text, TextInput, View } from 'react-native'

import { useVisitorToken } from '@/bd/useBd'
import { useChat } from '@/bd/useChat'
import { KeyboardScreen } from '@/components/KeyboardScreen'
import { shop, styles as ui } from '@/components/shop'

export default function ChatScreen() {
  const visitorToken = useVisitorToken()
  const { messages, error, send, ready } = useChat(visitorToken)
  const [draft, setDraft] = useState('')

  async function submit() {
    const text = draft.trim()
    if (!text) return
    setDraft('')
    await send(text)
  }

  return (
    <KeyboardScreen pinned>
      {error ? <Text style={styles.error}>{error}</Text> : null}

      <FlatList
        style={{ flex: 1 }}
        contentContainerStyle={ui.page}
        data={messages}
        keyExtractor={(item) => item.id}
        ListEmptyComponent={<Text style={styles.empty}>Say hello.</Text>}
        renderItem={({ item }) => (
          <View style={styles.bubble}>
            <Text style={styles.role}>{item.role}</Text>
            <Text style={{ color: shop.text }}>{item.content}</Text>
          </View>
        )}
      />

      <View style={styles.composer}>
        <TextInput
          style={[ui.field, { flex: 1 }]}
          placeholder="Ask us anything…"
          placeholderTextColor={shop.muted}
          value={draft}
          onChangeText={setDraft}
          onSubmitEditing={submit}
          editable={ready}
        />
        <Pressable accessibilityRole="button" onPress={submit} disabled={!ready} style={[ui.button, !ready && { opacity: 0.5 }]}>
          <Text style={ui.buttonText}>Send</Text>
        </Pressable>
      </View>
    </KeyboardScreen>
  )
}

const styles = StyleSheet.create({
  bubble: { padding: 12, gap: 2 },
  role: { fontSize: 11, textTransform: 'uppercase', color: shop.muted },
  composer: { flexDirection: 'row', alignItems: 'center', gap: 8, padding: 12, borderTopWidth: 1, borderTopColor: shop.border },
  empty: { padding: 24, color: shop.muted, textAlign: 'center' },
  error: { padding: 10, backgroundColor: '#fee2e2', color: '#991b1b', fontSize: 12 },
})
