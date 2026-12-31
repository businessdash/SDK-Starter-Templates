import { Linking, Text } from 'react-native'

import { BdForm, type BdFormClient } from '@/bd-forms'
import { getBd } from '@/bd/client'
import { pickFiles, renderIcon } from '@/bd/forms'
import type { PostBlock } from '@/shop/post-blocks'
import { styles as ui } from './shop'

/**
 * A form in a post, drawn natively. The source on each submission is the
 * post, so the lead says which one it came from. Before the app has its key,
 * the form's page on the web is a tap away.
 */
export function PostForm({ form, post }: { form: Extract<PostBlock, { kind: 'form' }>; post: string }) {
  const bd = getBd()
  if (bd) {
    return (
      <BdForm
        form={form.slug}
        client={bd as unknown as BdFormClient}
        submitOptions={{ source: `blog:${post}` }}
        scrollable={false}
        pickFiles={pickFiles}
        renderIcon={renderIcon}
      />
    )
  }
  const { url } = form
  return url ? (
    <Text accessibilityRole="link" onPress={() => Linking.openURL(url)} style={ui.link}>
      {form.name}
    </Text>
  ) : null
}
