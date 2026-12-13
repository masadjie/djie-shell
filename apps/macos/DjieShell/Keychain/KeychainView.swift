import AppKit
import SwiftUI

struct KeychainView: View {
    @Environment(AppModel.self) private var model
    @State private var sheet: Sheet?

    enum Sheet: Identifiable {
        case generate, importKey
        case identity(Credential)
        var id: String {
            switch self {
            case .generate: "generate"
            case .importKey: "import"
            case .identity(let c): "identity-\(c.id)"
            }
        }
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                HStack(spacing: 10) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Keychain").font(.system(size: 26, weight: .bold, design: .rounded))
                        Text(L("Identitas login dan SSH key tersimpan terenkripsi di vault. Pilih di host lewat Credentials."))
                            .font(.callout).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Button { sheet = .identity(.blank()) } label: { Label(L("Identitas baru"), systemImage: "person.text.rectangle") }
                        .buttonStyle(SecondaryButtonStyle())
                    Button { sheet = .importKey } label: { Label(L("Import"), systemImage: "square.and.arrow.down") }
                        .buttonStyle(SecondaryButtonStyle())
                    Button { sheet = .generate } label: { Label(L("Generate Key"), systemImage: "sparkles") }
                        .buttonStyle(PrimaryButtonStyle())
                }

                identities

                Text(L("SSH Key")).font(.system(size: 15, weight: .semibold))
                if model.keys.isEmpty {
                    VStack(spacing: 14) {
                        Image(systemName: "key.horizontal")
                            .font(.system(size: 40, weight: .light))
                            .foregroundStyle(Theme.brandGradient)
                            .symbolEffect(.wiggle, options: .repeat(.periodic(delay: 2.5)))
                        Text(L("Belum ada SSH key")).font(.title3.bold())
                        Text(L("Generate key Ed25519 baru atau import dari ~/.ssh.")).foregroundStyle(.secondary)
                    }
                    .frame(maxWidth: .infinity).padding(.top, 30)
                } else {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 320), spacing: 12)], spacing: 12) {
                        ForEach(Array(model.keys.enumerated()), id: \.element.id) { i, k in
                            KeyCard(key: k).staggerIn(i, base: 0)
                        }
                    }
                }
            }
            .padding(28)
        }
        .sheet(item: $sheet) { s in
            switch s {
            case .generate: GenerateKeySheet()
            case .importKey: ImportKeySheet()
            case .identity(let c): IdentitySheet(original: c)
            }
        }
    }

    @ViewBuilder
    private var identities: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L("Identitas")).font(.system(size: 15, weight: .semibold))
            if model.credentials.isEmpty {
                HStack(spacing: 12) {
                    Image(systemName: "person.text.rectangle").font(.system(size: 22, weight: .light)).foregroundStyle(Theme.accent)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(L("Belum ada identitas")).font(.system(size: 13, weight: .medium))
                        Text(L("Simpan username dan password atau SSH key sekali, lalu pilih di banyak host. Ganti password di satu tempat, semua host ikut."))
                            .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                    Spacer()
                    Button(L("Buat identitas")) { sheet = .identity(.blank()) }.buttonStyle(SecondaryButtonStyle())
                }
                .padding(14)
                .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Theme.card))
                .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Theme.ink.opacity(0.08)))
            } else {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 320), spacing: 12)], spacing: 12) {
                    ForEach(Array(model.credentials.enumerated()), id: \.element.id) { i, c in
                        IdentityCard(credential: c) { sheet = .identity(c) }.staggerIn(i, base: 0)
                    }
                }
            }
        }
    }
}

struct IdentityCard: View {
    @Environment(AppModel.self) private var model
    let credential: Credential
    let edit: () -> Void
    @State private var hover = false
    @State private var confirmDelete = false

    private var usedBy: Int { model.ownHosts.filter { $0.credentialId == credential.id }.count }

    var body: some View {
        HStack(spacing: 12) {
            ZStack {
                RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Theme.accent.opacity(0.15))
                Image(systemName: "person.text.rectangle.fill").font(.system(size: 16, weight: .semibold)).foregroundStyle(Theme.accent)
            }
            .frame(width: 40, height: 40)
            VStack(alignment: .leading, spacing: 3) {
                Text(credential.title).font(.system(size: 14, weight: .semibold)).lineLimit(1)
                Text(credential.summary).font(.system(size: 11, design: .monospaced)).foregroundStyle(.secondary).lineLimit(1)
                Text(usedBy == 0 ? L("Belum dipakai") : L("Dipakai {} host", usedBy)).font(.caption).foregroundStyle(.tertiary)
            }
            Spacer()
            IconButton(symbol: "pencil", help: L("Edit"), action: edit)
            IconButton(symbol: "trash", help: L("Hapus"), tint: .red) { confirmDelete = true }
        }
        .padding(14)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(hover ? Theme.cardHover : Theme.card))
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Theme.ink.opacity(hover ? 0.14 : 0.08)))
        .animation(.djieHover, value: hover)
        .onHover { hover = $0 }
        .contentShape(Rectangle())
        .onTapGesture(count: 2, perform: edit)
        .confirmDelete($confirmDelete, title: L("Hapus identitas “{}”?", credential.title),
                       message: usedBy > 0
                           ? L("{} host yang memakai identitas ini tetap bisa login dengan username dan kredensial terakhirnya, tapi tidak lagi ikut berubah.", usedBy)
                           : L("Tindakan ini tidak bisa dibatalkan.")) {
            model.delete(credential)
        }
    }
}

/// Buat atau ubah identitas. `onSaved` dipanggil dengan identitas yang tersimpan (mis. untuk langsung dipilih di host).
struct IdentitySheet: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    let original: Credential
    var onSaved: (Credential) -> Void = { _ in }
    @State private var c: Credential
    @State private var showPassword = false
    @State private var creatingKey = false

    init(original: Credential, onSaved: @escaping (Credential) -> Void = { _ in }) {
        self.original = original
        self.onSaved = onSaved
        _c = State(initialValue: original)
    }

    private var isNew: Bool { original.id.isEmpty }
    private var usedBy: Int { isNew ? 0 : model.ownHosts.filter { $0.credentialId == original.id }.count }
    private var canSave: Bool {
        !c.username.trimmingCharacters(in: .whitespaces).isEmpty && (c.auth != .key || c.keyId != nil)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(isNew ? L("Identitas baru") : L("Edit identitas")).font(.title3.bold())
            Text(L("Username dan cara login yang bisa dipilih di banyak host."))
                .font(.callout).foregroundStyle(.secondary)
            FieldRow(icon: "tag") { TextField(L("Label (mis. Deploy kantor)"), text: $c.label).textFieldStyle(.plain) }
            FieldRow(icon: "person.fill") { TextField(L("Username"), text: $c.username).textFieldStyle(.plain) }
            Picker("", selection: $c.auth.animation(.djie)) {
                Text(L("Password")).tag(AuthMethod.password)
                Text(L("SSH Key")).tag(AuthMethod.key)
                Text(L("Agent")).tag(AuthMethod.agent)
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            switch c.auth {
            case .password:
                FieldRow(icon: "ellipsis.rectangle") {
                    Group {
                        if showPassword { TextField(L("Password"), text: passwordBinding) } else { SecureField(L("Password"), text: passwordBinding) }
                    }
                    .textFieldStyle(.plain)
                    Button { showPassword.toggle() } label: { Image(systemName: showPassword ? "eye" : "eye.slash") }
                        .buttonStyle(.plain).foregroundStyle(.secondary)
                }
                Text(L("Kosongkan jika ingin mengetik password saat connect.")).font(.caption).foregroundStyle(.tertiary)
            case .key:
                Menu {
                    ForEach(model.keys) { k in
                        Button { c.keyId = k.id } label: {
                            Label("\(k.label) · \(k.keyType)", systemImage: c.keyId == k.id ? "checkmark" : "key")
                        }
                    }
                    if !model.keys.isEmpty { Divider() }
                    Button(L("Buat / impor SSH key…")) { creatingKey = true }
                } label: {
                    HStack(spacing: 10) {
                        Image(systemName: "key.fill").foregroundStyle(Theme.accent)
                        Text(model.key(id: c.keyId)?.label ?? L("Pilih SSH key")).font(.system(size: 13, weight: .medium))
                        Spacer()
                        Image(systemName: "chevron.up.chevron.down").font(.caption).foregroundStyle(.secondary)
                    }
                    .padding(.horizontal, 12).padding(.vertical, 10)
                    .background(Theme.field, in: RoundedRectangle(cornerRadius: 10))
                    .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(Theme.ink.opacity(0.1)))
                }
                .menuStyle(.button).buttonStyle(.plain)
            case .agent:
                Label(L("Memakai SSH agent sistem (mis. 1Password, ssh-agent)."), systemImage: "person.badge.key")
                    .font(.callout).foregroundStyle(.secondary)
            }
            if usedBy > 0 {
                Label(L("{} host memakai identitas ini dan ikut berubah saat disimpan.", usedBy), systemImage: "info.circle")
                    .font(.caption).foregroundStyle(.secondary)
            }
            HStack {
                Spacer()
                Button(L("Batal")) { dismiss() }.buttonStyle(SecondaryButtonStyle()).keyboardShortcut(.cancelAction)
                Button(L("Simpan")) {
                    var item = c
                    item.username = item.username.trimmingCharacters(in: .whitespaces)
                    item.label = item.label.trimmingCharacters(in: .whitespaces)
                    if item.auth != .password { item.password = nil }
                    if item.auth != .key { item.keyId = nil }
                    if let saved = model.save(item) {
                        onSaved(saved)
                        dismiss()
                    }
                }
                .buttonStyle(PrimaryButtonStyle())
                .keyboardShortcut(.return)
                .disabled(!canSave)
            }
        }
        .padding(24)
        .frame(width: 460)
        .sheet(isPresented: $creatingKey) {
            GenerateKeySheet()
        }
    }

    private var passwordBinding: Binding<String> {
        Binding(get: { c.password ?? "" }, set: { c.password = $0.isEmpty ? nil : $0 })
    }
}

struct KeyCard: View {
    @Environment(AppModel.self) private var model
    let key: SshKey
    @State private var hover = false
    @State private var copied = false
    @State private var renaming = false
    @State private var newLabel = ""
    @State private var confirmDelete = false

    private var usedBy: Int { model.hosts.filter { $0.keyId == key.id }.count }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 12) {
                ZStack {
                    RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Theme.brandGradient.opacity(0.9))
                    Image(systemName: "key.fill").font(.system(size: 16, weight: .bold)).foregroundStyle(.black.opacity(0.7))
                }
                .frame(width: 40, height: 40)
                VStack(alignment: .leading, spacing: 3) {
                    if renaming {
                        TextField(L("Label"), text: $newLabel, onCommit: {
                            model.renameKey(key, to: newLabel)
                            renaming = false
                        })
                        .textFieldStyle(.roundedBorder)
                    } else {
                        Text(key.label).font(.system(size: 14, weight: .semibold))
                    }
                    HStack(spacing: 6) {
                        Text(key.keyType.replacingOccurrences(of: "ssh-", with: "").uppercased())
                            .font(.system(size: 10, weight: .bold))
                            .padding(.horizontal, 6).padding(.vertical, 2)
                            .background(Theme.accent.opacity(0.15), in: Capsule())
                            .foregroundStyle(Theme.accent)
                        if key.passphrase != nil {
                            Image(systemName: "lock.fill").font(.system(size: 10)).foregroundStyle(.secondary)
                        }
                        Text(usedBy == 0 ? L("Belum dipakai") : L("Dipakai {} host", usedBy))
                            .font(.caption).foregroundStyle(.secondary)
                    }
                }
                Spacer()
            }

            Text(key.fingerprint)
                .font(.system(size: 11, design: .monospaced))
                .foregroundStyle(.secondary)
                .lineLimit(1).truncationMode(.middle)
                .textSelection(.enabled)

            HStack(spacing: 8) {
                Button {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(key.publicKey, forType: .string)
                    withAnimation(.djieSnappy) { copied = true }
                    DispatchQueue.main.asyncAfter(deadline: .now() + 1.6) { withAnimation(.djie) { copied = false } }
                } label: {
                    Label(copied ? L("Tersalin!") : L("Salin public key"), systemImage: copied ? "checkmark" : "doc.on.doc")
                        .contentTransition(.symbolEffect(.replace))
                }
                .buttonStyle(SecondaryButtonStyle())
                .tint(copied ? Theme.accent : nil)
                Spacer()
                IconButton(symbol: "pencil", help: L("Ganti nama")) { newLabel = key.label; renaming = true }
                IconButton(symbol: "trash", help: L("Hapus"), tint: .red) { confirmDelete = true }
            }
        }
        .padding(14)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(hover ? Theme.cardHover : Theme.card))
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Theme.ink.opacity(hover ? 0.14 : 0.08)))
        .offset(y: hover ? -1 : 0)
        .shadow(color: Theme.shadow.opacity(hover ? 1 : 0), radius: 12, y: 6)
        .animation(.djieHover, value: hover)
        .onHover { hover = $0 }
        .confirmationDialog(L("Hapus key “{}”?", key.label), isPresented: $confirmDelete) {
            Button(L("Hapus"), role: .destructive) { model.deleteKey(key) }
        } message: {
            Text(usedBy > 0 ? L("{} host yang memakai key ini akan kehilangan key-nya.", usedBy) : L("Tindakan ini tidak bisa dibatalkan."))
        }
    }
}

struct GenerateKeySheet: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var label = ""
    @State private var result: SshKey?
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            if let k = result {
                Label(L("Key berhasil dibuat"), systemImage: "checkmark.seal.fill")
                    .font(.title3.bold())
                    .foregroundStyle(Theme.accent)
                    .symbolEffect(.bounce, value: result?.id)
                Text(LocalizedStringKey(L("Tambahkan public key ini ke `~/.ssh/authorized_keys` di server.")))
                    .font(.callout).foregroundStyle(.secondary)
                Text(k.publicKey)
                    .font(.system(size: 11, design: .monospaced))
                    .textSelection(.enabled)
                    .padding(10)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(Theme.field, in: RoundedRectangle(cornerRadius: 8))
                HStack {
                    Spacer()
                    Button(L("Salin & tutup")) {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString(k.publicKey, forType: .string)
                        model.flash(L("Public key disalin"))
                        dismiss()
                    }
                    .buttonStyle(PrimaryButtonStyle())
                }
                .transition(.opacity)
            } else {
                Text(L("Generate SSH key")).font(.title3.bold())
                Text(L("Membuat pasangan key Ed25519 baru — cepat, aman, dan didukung semua server modern."))
                    .font(.callout).foregroundStyle(.secondary)
                TextField(L("Label (mis. MacBook kantor)"), text: $label).djieField()
                if let error { Text(error).font(.caption).foregroundStyle(.red) }
                HStack {
                    Spacer()
                    Button(L("Batal")) { dismiss() }.buttonStyle(SecondaryButtonStyle())
                    Button(L("Generate")) {
                        do { withAnimation(.djie) { result = try? model.generateKey(label: label) } }
                        if result == nil { error = L("Gagal membuat key") }
                    }
                    .buttonStyle(PrimaryButtonStyle())
                    .keyboardShortcut(.return)
                }
            }
        }
        .padding(24)
        .frame(width: 460)
        .animation(.djie, value: result?.id)
    }
}

struct ImportKeySheet: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var label = ""
    @State private var pem = ""
    @State private var passphrase = ""
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L("Import SSH key")).font(.title3.bold())
            Text(LocalizedStringKey(L("Pilih file private key (mis. `~/.ssh/id_ed25519`) atau tempel isinya. Format OpenSSH.")))
                .font(.callout).foregroundStyle(.secondary)
            TextField(L("Label"), text: $label).djieField()
            ZStack(alignment: .topLeading) {
                TextEditor(text: $pem)
                    .font(.system(size: 11, design: .monospaced))
                    .scrollContentBackground(.hidden)
                    .padding(6)
                if pem.isEmpty {
                    Text(L("-----BEGIN OPENSSH PRIVATE KEY-----")).font(.system(size: 11, design: .monospaced))
                        .foregroundStyle(.tertiary).padding(11).allowsHitTesting(false)
                }
            }
            .frame(height: 140)
            .background(Theme.field, in: RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(Theme.ink.opacity(0.1)))
            SecureField(L("Passphrase (jika ada)"), text: $passphrase).djieField()
            if let error {
                Text(error).font(.caption).foregroundStyle(.red).transition(.opacity)
            }
            HStack {
                Button { pickFile() } label: { Label(L("Pilih file…"), systemImage: "folder") }
                    .buttonStyle(SecondaryButtonStyle())
                Spacer()
                Button(L("Batal")) { dismiss() }.buttonStyle(SecondaryButtonStyle())
                Button(L("Import")) {
                    do {
                        try model.importKey(label: label, privateKey: pem, passphrase: passphrase.isEmpty ? nil : passphrase)
                        model.flash(L("Key “{}” diimport", label.isEmpty ? "SSH key" : label))
                        dismiss()
                    } catch {
                        withAnimation(.djie) { self.error = Lmsg(error.localizedDescription) }
                    }
                }
                .buttonStyle(PrimaryButtonStyle())
                .disabled(pem.isEmpty)
            }
        }
        .padding(24)
        .frame(width: 520)
    }

    private func pickFile() {
        let panel = NSOpenPanel()
        panel.showsHiddenFiles = true
        panel.directoryURL = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".ssh")
        panel.allowsMultipleSelection = false
        panel.message = L("Pilih private key (bukan file .pub)")
        if panel.runModal() == .OK, let url = panel.url, let text = try? String(contentsOf: url, encoding: .utf8) {
            pem = text
            if label.isEmpty { label = url.lastPathComponent }
        }
    }
}
