import SwiftUI

enum Links {
    static let website = URL(string: "https://masadjie.github.io/djie-shell/")!
    static let github = URL(string: "https://github.com/masadjie/djie-shell")!
    static let issues = URL(string: "https://github.com/masadjie/djie-shell/issues")!
    static let releases = URL(string: "https://github.com/masadjie/djie-shell/releases")!
    static let privacy = URL(string: "https://masadjie.github.io/djie-shell/privacy.html")!
    static let terms = URL(string: "https://masadjie.github.io/djie-shell/terms.html")!
    static let saweria = URL(string: "https://saweria.co/adjiedotapk")!
}

// MARK: - Tentang

struct AboutView: View {
    @Environment(\.openURL) private var openURL
    @State private var appear = false

    private var version: String {
        let v = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "?"
        let b = Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "?"
        return L("Versi {} ({})", v, b)
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 24) {
                VStack(spacing: 14) {
                    DjieLogo(size: 96)
                        .scaleEffect(appear ? 1 : 0.7)
                        .rotationEffect(.degrees(appear ? 0 : -12))
                        .opacity(appear ? 1 : 0)
                    Text("Djie Shell").font(.system(size: 34, weight: .heavy, design: .rounded))
                        .staggerIn(1, base: 0.1)
                    TypewriterText(L("Semua servermu, satu terminal."), delay: 0.4)
                        .font(.system(size: 14, design: .monospaced))
                        .foregroundStyle(.secondary)
                        .frame(height: 20)
                    HStack(spacing: 6) {
                        badge(version.uppercased(), Theme.accent)
                        badge(L("CORE {}", coreVersion()), Theme.accent2)
                        badge("MIT", Theme.accent3)
                    }
                    .staggerIn(2, base: 0.1)
                }
                .padding(.top, 12)

                Text(L("SSH client native untuk iPhone & iPad — gratis, tanpa iklan, tanpa server. Host, SSH key, dan snippet dienkripsi di perangkatmu dan tersinkron lewat Google Drive milikmu sendiri."))
                    .multilineTextAlignment(.center)
                    .foregroundStyle(.secondary)
                    .staggerIn(3, base: 0.1)

                LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], spacing: 10) {
                    link(L("Website"), "globe", Links.website)
                    link(L("GitHub"), "chevron.left.forwardslash.chevron.right", Links.github)
                    link(L("Catatan rilis"), "sparkles", Links.releases)
                    link(L("Laporkan bug"), "ladybug", Links.issues)
                }
                .staggerIn(4, base: 0.1)

                VStack(spacing: 0) {
                    row(L("Dibuat oleh"), "Adjie Kurniawan")
                    row(L("Kontributor"), "Dimas Ardiansyah Putra (@dimasardnsyh)")
                    row(L("Antarmuka"), "SwiftUI (native iOS)")
                    row(L("Inti"), "djie-core · Rust")
                    row(L("Enkripsi"), "Argon2id + XChaCha20-Poly1305")
                    row(L("Terminal"), "SwiftTerm · russh")
                    row(L("Sync"), L("Google Drive (appDataFolder), zero-knowledge"), last: true)
                }
                .glassCard(padding: 4, radius: 18)
                .staggerIn(5, base: 0.1)

                ChangelogView()
                    .staggerIn(6, base: 0.1)

                HStack(spacing: 16) {
                    Link(L("Kebijakan Privasi"), destination: Links.privacy)
                    Link(L("Syarat Layanan"), destination: Links.terms)
                }
                .font(.footnote)
                .foregroundStyle(.secondary)

                Text(L("© 2026 Adjie Kurniawan · Lisensi MIT"))
                    .font(.caption).foregroundStyle(.tertiary)
                    .padding(.bottom, 24)
            }
            .padding(.horizontal, 20)
            .frame(maxWidth: 560)
            .frame(maxWidth: .infinity)
        }
        .djiePage()
        .navigationTitle(L("Tentang"))
        .navigationBarTitleDisplayMode(.inline)
        .onAppear { withAnimation(.spring(response: 0.6, dampingFraction: 0.65)) { appear = true } }
    }

    private func badge(_ t: String, _ c: Color) -> some View {
        Text(t).font(.system(size: 10, weight: .bold, design: .monospaced))
            .padding(.horizontal, 8).padding(.vertical, 4)
            .background(c.opacity(0.15), in: Capsule())
            .foregroundStyle(c)
    }

    private func link(_ title: String, _ icon: String, _ url: URL) -> some View {
        Button { openURL(url) } label: { Label(title, systemImage: icon) }
            .buttonStyle(SecondaryButtonStyle())
    }

    private func row(_ label: String, _ value: String, last: Bool = false) -> some View {
        VStack(spacing: 0) {
            HStack(alignment: .top) {
                Text(label).foregroundStyle(.secondary)
                Spacer()
                Text(value).multilineTextAlignment(.trailing)
            }
            .font(.footnote)
            .padding(.horizontal, 14).padding(.vertical, 11)
            if !last { Divider().padding(.horizontal, 14) }
        }
    }
}

// MARK: - Donasi

/// Donasi lewat Saweria (QRIS, GoPay, OVO, DANA, LinkAja). Di iPhone cukup buka halamannya.
struct DonateView: View {
    @Environment(\.openURL) private var openURL
    @State private var copied = false
    @State private var beat = false

    var body: some View {
        ScrollView {
            VStack(spacing: 22) {
                ZStack {
                    Circle().fill(RadialGradient(colors: [Color(hex: "#F0616D").opacity(Theme.calm ? 0 : 0.35), .clear], center: .center, startRadius: 0, endRadius: 110))
                        .frame(width: 220, height: 220)
                    Image(systemName: "cup.and.saucer.fill")
                        .font(.system(size: 54, weight: .semibold))
                        .foregroundStyle(LinearGradient(colors: [Color(hex: "#F2A65A"), Color(hex: "#F0616D")], startPoint: .top, endPoint: .bottom))
                        .frame(width: 112, height: 112)
                        .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 32, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 32, style: .continuous).strokeBorder(Theme.cardStroke))
                        .overlay(alignment: .topTrailing) {
                            Image(systemName: "heart.fill").font(.system(size: 22)).foregroundStyle(Color(hex: "#F0616D"))
                                .scaleEffect(beat ? 1.15 : 0.9)
                                .offset(x: 10, y: -10)
                                .animation(.easeInOut(duration: 0.8).repeatForever(autoreverses: true), value: beat)
                        }
                }
                .frame(height: 170)
                .staggerIn(0, base: 0.05)

                VStack(alignment: .leading, spacing: 10) {
                    Text(L("DONASI")).font(.system(size: 11, weight: .semibold, design: .monospaced)).tracking(2)
                        .foregroundStyle(Theme.accent)
                    Text(L("Traktir kopi\npembuatnya."))
                        .font(.system(size: 34, weight: .heavy, design: .rounded))
                    (Text(L("Djie Shell dibuat oleh ")) + Text("Adjie Kurniawan").bold()
                        + Text(L(" dan dibagikan gratis. Donasi membantu fitur berikutnya lahir lebih cepat.")))
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .staggerIn(1, base: 0.05)

                VStack(alignment: .leading, spacing: 12) {
                    step(1, L("Buka halaman Saweria"))
                    step(2, L("Isi nominal seikhlasnya dan pesan (boleh pakai nama samaran)."))
                    step(3, L("Bayar lewat QRIS, GoPay, OVO, DANA, atau LinkAja — selesai, tanpa perlu kirim bukti transfer."))
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .glassCard(padding: 16, radius: 20)
                .staggerIn(2, base: 0.1)

                VStack(spacing: 10) {
                    Button { openURL(Links.saweria) } label: {
                        Label(L("Dukung lewat Saweria"), systemImage: "heart.fill")
                    }
                    .buttonStyle(PrimaryButtonStyle())
                    Button {
                        UIPasteboard.general.string = Links.saweria.absoluteString
                        withAnimation(.djieSnappy) { copied = true }
                        DispatchQueue.main.asyncAfter(deadline: .now() + 1.6) { withAnimation(.djie) { copied = false } }
                    } label: {
                        Label(copied ? L("Tersalin!") : L("Salin link"), systemImage: copied ? "checkmark" : "link")
                            .contentTransition(.symbolEffect(.replace))
                    }
                    .buttonStyle(SecondaryButtonStyle())
                    Text("saweria.co/adjiedotapk").font(.caption.monospaced()).foregroundStyle(.secondary)
                }
                .staggerIn(3, base: 0.1)
            }
            .padding(.horizontal, 20).padding(.bottom, 30)
            .frame(maxWidth: 560)
            .frame(maxWidth: .infinity)
        }
        .djiePage()
        .navigationTitle(L("Donasi"))
        .navigationBarTitleDisplayMode(.inline)
        .onAppear { beat = true }
    }

    private func step(_ n: Int, _ text: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text("\(n)").font(.system(size: 12, weight: .bold, design: .rounded)).foregroundStyle(.black.opacity(0.85))
                .frame(width: 22, height: 22).background(Theme.brandGradient, in: Circle())
            Text(text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }
}
