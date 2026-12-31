import { createBdWrappedImage } from '@businessdash/sdk/react-native'
import { Image, type StyleProp, Text, type TextStyle, View } from 'react-native'

/**
 * A picture with text wrapped around it. On a phone the picture is full width
 * and the text goes under it; on a tablet the text runs beside it, then
 * underneath.
 *
 *     <BdWrappedImage src={url} alt="Our oven" aspectRatio={3 / 2}
 *       text="We bake from four in the morning…" size="half" side="right" />
 */
export const BdWrappedImage = createBdWrappedImage<StyleProp<TextStyle>>({ Image, Text, View })
