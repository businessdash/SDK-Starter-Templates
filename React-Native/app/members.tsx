import { ScrollView, Text, View } from 'react-native'

import { Paywall } from '@/components/Paywall'
import { shop, styles as ui } from '@/components/shop'

/**
 * A screen for customers with a plan. `null` lets any plan in; put a plan's key
 * there ("pro") to ask for that one.
 *
 * These words ship inside the app, so they aren't secret. Load anything
 * private from a server that checks the customer's plan.
 */
export default function MembersScreen() {
  return (
    <ScrollView>
      <Paywall name={null} screen="/members">
        <View style={[ui.page, { padding: 24, gap: 12 }]}>
          <Text accessibilityRole="header" style={{ fontSize: 24, fontWeight: '800', color: shop.text }}>
            Welcome, member
          </Text>
          <Text>This page is only for customers with a plan.</Text>
          <Text>To change what's here, or which plan opens it, edit app/members.tsx.</Text>
        </View>
      </Paywall>
    </ScrollView>
  )
}
