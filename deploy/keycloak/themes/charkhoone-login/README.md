# Charkhoone login theme source capture — draft

Ten text files were supplied by the operator in a gzip tar archive and verified byte-for-byte against the reported server SHA-256 values. The two PNG assets reuse existing Git blobs whose hashes the operator verified on the live server. No source was reconstructed or reformatted. The extra login.ftl, field.ftl and login/css/charkhoone.css were present in the final inventory and are preserved as supplied.

Three font binaries are deliberately not committed here. The exact deployed filenames and SHA-256 values are recorded below for provenance and controlled local provisioning:
- 3146272aa7a4924e-s.p.21se6xk6bxqs6.woff2: 07c90f3690c05c7722300d9933824191a77f5eb8367e498a07ffc9552f2c2635
- 413d8ff922cbc3a2-s.2avnhkksosb5d.woff2: 454d44a1112afe0a95f40216cd231d0fb725269e31c8692ff36003c56eb23d7c
- f13113086225013b-s.10ayu6ka6csf1.woff2: a448627c36553c00e67cc488376e13f8f4211f3ddc9d12de22e48a468d306a90

Confirm the origin and license of these exact generated font assets and provision them in the theme's login/resources/fonts directory on the target using the approved source/build process. Until then, the theme is not a self-contained release asset. No live mount, realm setting, image or deployment is changed by this capture. Review the copied Keycloak template overrides against the exact deployed Keycloak 26.7.3 parent and upstream license/notice requirements before release. Verify normal login, incorrect credentials, required actions, alternate login flows, accessibility and client isolation with the real provider before approval. The displayed admin username label and placeholder and fallback language are preserved as supplied, not corrected in this capture.

## Packaging

Use the SHA256SUMS manifest and `scripts/release/verify-keycloak-theme.py` to verify source and the complete external runtime directory. The opt-in Compose override and operator instructions are in `../../production-setup.md`. The original operator script copied the fonts from the deployed Next.js static media; `apps/web/src/app/layout.tsx` declares Vazirmatn via next/font/google. This establishes the technical path, not licensing or independent reproducibility of the exact font binaries.
