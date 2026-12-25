import { Text as NativeText, type TextProps } from "react-native";
import { localizeDisplayText, toPersianContractText } from "@/pdf/contractPdfTypes";

// The UI is Persian even when the device's locale formats a server value with
// Latin or Arabic-Indic digits. Keep the native Text layout and event props,
// and localize only the displayed/accessibility text, never state or payloads.
export function PersianText({ children, accessibilityLabel, accessibilityHint, ...props }: TextProps) {
  return <NativeText {...props}
    accessibilityLabel={accessibilityLabel === undefined ? undefined : toPersianContractText(accessibilityLabel)}
    accessibilityHint={accessibilityHint === undefined ? undefined : toPersianContractText(accessibilityHint)}>
    {localizeDisplayText(children)}
  </NativeText>;
}
