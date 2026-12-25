import { Platform, View } from "react-native";
import { PersianText as Text } from "@/components/PersianText";
import { WebView } from "react-native-webview";
import { acceptContractPdfMessage, contractPdfReaderOrigin, contractPdfReaderUrl, isContractPdfReaderUrl, type ContractDraft } from "./contractPdfTypes";

const localPage = require("./generated/contractPdfPage") as string;

export function ContractPdfPicker({ onRead, onReaderError }: { onRead: (draft: ContractDraft) => void; onReaderError?: () => void }) {
  if (Platform.OS === "web") {
    return <Text>برای خواندن PDF، از اپ اندروید یا صفحهٔ ثبت قرارداد در نسخهٔ وب چارخونه استفاده کنید.</Text>;
  }
  return <View style={{ minHeight: 250 }}>
    <WebView style={{ minHeight: 250 }} source={{ html: localPage, baseUrl: contractPdfReaderUrl }} originWhitelist={[contractPdfReaderOrigin]}
      onShouldStartLoadWithRequest={(request) => isContractPdfReaderUrl(request.url)}
      javaScriptEnabled javaScriptCanOpenWindowsAutomatically={false} setSupportMultipleWindows={false}
      mixedContentMode="never" allowFileAccess={false}
      allowFileAccessFromFileURLs={false} allowUniversalAccessFromFileURLs={false}
      domStorageEnabled={false} cacheEnabled={false} sharedCookiesEnabled={false} thirdPartyCookiesEnabled={false}
      incognito
      onError={() => onReaderError?.()}
      onRenderProcessGone={() => onReaderError?.()}
      onMessage={({ nativeEvent }) => {
        if (!isContractPdfReaderUrl(nativeEvent.url)) return;
        const draft = acceptContractPdfMessage(nativeEvent.data);
        if (draft) onRead(draft);
        else onReaderError?.();
      }}
    />
  </View>;
}
