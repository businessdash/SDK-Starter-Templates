import { type Href, Link, Tabs } from 'expo-router'
import { useEffect } from 'react'
import { Pressable, Text, View } from 'react-native'

import { refreshCartCount, useCartCount } from '@/bd/cart-count'
import { BdLogo } from '@/bd/logo'
import { styles as ui } from '@/components/shop'
import { tabIcon } from '@/components/TabIcon'

function HeaderLink({ href, label }: { href: Href; label: string }) {
  return (
    <Link href={href} asChild>
      <Pressable accessibilityRole="link" style={{ minHeight: 44, justifyContent: 'center', paddingHorizontal: 10 }}>
        <Text style={ui.link}>{label}</Text>
      </Pressable>
    </Link>
  )
}

export default function TabsLayout() {
  const inCart = useCartCount()

  // The badge at launch; screens that change the cart keep it current.
  useEffect(() => {
    void refreshCartCount()
  }, [])

  return (
    // While the keyboard is open the page gets the bar's room. The names stay
    // small, as in the phone's own apps: larger ones don't fit under six icons.
    <Tabs screenOptions={{ tabBarHideOnKeyboard: true, tabBarAllowFontScaling: false }}>
      <Tabs.Screen name="index" options={{
          title: 'Shop',
          tabBarIcon: tabIcon('shop'),
          // The business's square logo, changed from the dashboard with no app update.
          headerLeft: () => <BdLogo kind="app" style={{ width: 32, height: 32, marginLeft: 16, borderRadius: 7 }} />,
          headerRight: () => <HeaderLink href="/plans" label="Plans" />,
        }}
      />
      <Tabs.Screen
        name="cart"
        options={{
          title: 'Cart',
          tabBarIcon: tabIcon('cart'),
          tabBarBadge: inCart > 0 ? inCart : undefined,
          tabBarAccessibilityLabel: inCart > 0 ? `Cart, ${inCart} ${inCart === 1 ? 'item' : 'items'}` : 'Cart',
        }}
      />
      <Tabs.Screen name="blog" options={{ title: 'Blog', tabBarIcon: tabIcon('blog') }} />
      <Tabs.Screen name="chat" options={{ title: 'Chat', tabBarIcon: tabIcon('chat') }} />
      <Tabs.Screen name="form" options={{ title: 'Form', tabBarIcon: tabIcon('form') }} />
      <Tabs.Screen
        name="account"
        options={{
          title: 'Account',
          tabBarIcon: tabIcon('account'),
          // Here, so they're there signed in or out.
          headerRight: () => (
            <View style={{ flexDirection: 'row' }}>
              <HeaderLink href="/plans" label="Plans" />
              <HeaderLink href="/members" label="Members" />
            </View>
          ),
        }}
      />
    </Tabs>
  )
}
