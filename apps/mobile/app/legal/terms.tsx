import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { LegalDocumentScreen } from "@/components/LegalDocumentScreen";

export default function TermsScreen() {
  const { status } = useMobileAuth();
  return <LegalDocumentScreen document="terms" fallbackHref={status === "authenticated" ? "/(tenant)/home" : "/(auth)/login"} />;
}
