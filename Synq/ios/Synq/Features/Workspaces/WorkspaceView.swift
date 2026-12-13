//
//  WorkspaceView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct WorkspaceView: View {
    @Environment(SessionStore.self) private var session
    @Environment(\.scenePhase) private var scenePhase

    @State private var store: WorkspaceStore
    @State private var realtime: RealtimeClient
    @State private var path = NavigationPath()
    @State private var subscription: UUID?
    @State private var showAccount = false
    @State private var showNewWorkspace = false
    @State private var showNewChannel = false
    @State private var showNewConversation = false
    @State private var showInvitations = false
    @State private var showInvite = false
    @State private var confirmLeave = false
    @State private var leaveError: String?
    @State private var showOffline = false
    @State private var revoked = false

    init(api: APIClient) {
        _store = State(initialValue: WorkspaceStore(api: api))
        _realtime = State(initialValue: RealtimeClient(baseURL: api.baseURL))
    }

    var body: some View {
        NavigationStack(path: $path) {
            content
                .navigationTitle(store.selected?.name ?? "Synq")
                .toolbar { toolbar }
                .navigationDestination(for: Channel.self) { channel in
                    ChannelView(channel: channel)
                }
                .navigationDestination(for: Conversation.self) { conversation in
                    ConversationView(
                        conversationId: conversation.id,
                        title: conversation.name,
                        placeholder: "Message \(conversation.name)",
                        api: store.api
                    )
                }
        }
        .safeAreaInset(edge: .top, spacing: 0) {
            if showOffline {
                Text("Disconnected. Reconnecting…")
                    .font(.footnote)
                    .frame(maxWidth: .infinity)
                    .padding(6)
                    .background(.yellow.opacity(0.4))
            }
        }
        .task(id: realtime.status) {
            // trumpo persijungimo nerodom
            guard realtime.status != .online else {
                showOffline = false
                return
            }
            try? await Task.sleep(for: .seconds(2))
            if !Task.isCancelled && store.selectedId != nil {
                showOffline = true
            }
        }
        .alert("Access removed", isPresented: $revoked) {
            Button("OK") {}
        } message: {
            Text("You no longer have access to this workspace or conversation.")
        }
        .task { await store.load() }
        .onAppear {
            guard subscription == nil else { return }
            subscription = realtime.subscribe { event in
                store.handle(event)
                if case .accessRevoked(let scope, let id) = event, store.revokeAffectsScreen(scope: scope, id: id) {
                    path = NavigationPath()
                    revoked = true
                }
            }
        }
        .task(id: store.selectedId) {
            guard let id = store.selectedId else { return }
            realtime.onSignInRequired = {
                NotificationCenter.default.post(name: .signInRequired, object: nil)
            }
            realtime.start(workspaceId: id)
        }
        .onDisappear { realtime.stop() }
        .onChange(of: scenePhase) {
            // fone socket uždarom, grįžus prisijungiam ir pasivejam
            if scenePhase == .background {
                realtime.pause()
            } else if scenePhase == .active {
                realtime.resume()
            }
        }
        .sheet(isPresented: $showAccount) {
            AccountView()
        }
        .sheet(isPresented: $showNewWorkspace) {
            CreateWorkspaceView()
        }
        .sheet(isPresented: $showNewChannel) {
            CreateChannelView()
        }
        .sheet(isPresented: $showInvitations) {
            MyInvitationsView()
        }
        .sheet(isPresented: $showInvite) {
            if let workspace = store.selected {
                InviteView(workspace: workspace)
            }
        }
        .sheet(isPresented: $showNewConversation) {
            NewConversationView { conversation in
                path.append(conversation)
            }
        }
        .confirmationDialog("Leave \(store.selected?.name ?? "")?", isPresented: $confirmLeave, titleVisibility: .visible) {
            Button("Leave workspace", role: .destructive) {
                Task { await leaveWorkspace() }
            }
        } message: {
            Text("You will lose access to its channels and messages.")
        }
        .alert("Couldn't leave", isPresented: .constant(leaveError != nil)) {
            Button("OK") { leaveError = nil }
        } message: {
            Text(leaveError ?? "")
        }
        .onChange(of: store.selectedId) {
            path = NavigationPath()
        }
        .environment(store)
        .environment(realtime)
    }

    @ViewBuilder
    private var content: some View {
        if !store.loaded {
            ProgressView()
        } else if let workspace = store.selected {
            List {
                if let error = store.error {
                    Text(error).foregroundStyle(.red)
                }
                Section("Channels") {
                    ForEach(store.channels) { channel in
                        NavigationLink(value: channel) {
                            HStack {
                                Label(channel.name, systemImage: channel.visibility == .private ? "lock" : "number")
                                    .bold((store.conversation(channel.id)?.unreadCount ?? 0) > 0)
                                Spacer()
                                UnreadBadge(conversation: store.conversation(channel.id))
                            }
                        }
                    }
                    NavigationLink {
                        ChannelCatalogView(workspaceId: workspace.id)
                    } label: {
                        Label("Browse channels", systemImage: "magnifyingglass")
                    }
                    if workspace.myRole.isManager {
                        Button {
                            showNewChannel = true
                        } label: {
                            Label("New channel", systemImage: "plus")
                        }
                    }
                }
                Section("Direct messages") {
                    ForEach(store.conversations.filter { $0.type != .channel }) { conversation in
                        NavigationLink(value: conversation) {
                            HStack {
                                Label(conversation.name, systemImage: conversation.type == .group ? "person.2" : "person")
                                    .bold(conversation.unreadCount > 0)
                                if conversation.type == .direct {
                                    OnlineDot(online: isOnline(conversation))
                                }
                                Spacer()
                                UnreadBadge(conversation: conversation)
                            }
                        }
                    }
                    Button {
                        showNewConversation = true
                    } label: {
                        Label("New message", systemImage: "square.and.pencil")
                    }
                }
                Section {
                    NavigationLink {
                        MembersView(workspace: workspace)
                    } label: {
                        LabeledContent {
                            Text("\(workspace.memberCount)")
                        } label: {
                            Label("Members", systemImage: "person.2")
                        }
                    }
                    if workspace.myRole.isManager {
                        Button {
                            showInvite = true
                        } label: {
                            Label("Invite people", systemImage: "person.badge.plus")
                        }
                    }
                }
            }
            .id(workspace.id)
            .refreshable { await store.load() }
        } else {
            ContentUnavailableView {
                Label("No workspaces", systemImage: "person.3")
            } description: {
                Text(store.error ?? "Create a workspace or ask someone to invite you.")
            } actions: {
                Button("Create workspace") { showNewWorkspace = true }
                    .buttonStyle(.borderedProminent)
                Button("Invitations") { showInvitations = true }
            }
        }
    }

    private func leaveWorkspace() async {
        guard let workspace = store.selected, let userId = session.user?.id else { return }
        store.markLeft(workspace.id)
        do {
            try await store.api.removeMember(userId, from: workspace.id)
            await store.load()
        } catch {
            leaveError = error.userMessage
        }
    }

    private func isOnline(_ conversation: Conversation) -> Bool {
        let other = conversation.participants?.first { $0.userId != session.user?.id }
        return other.map { store.online.contains($0.userId) } ?? false
    }

    @ToolbarContentBuilder
    private var toolbar: some ToolbarContent {
        ToolbarItem(placement: .topBarLeading) {
            Menu {
                ForEach(store.workspaces) { workspace in
                    Button {
                        Task { await store.select(workspace.id) }
                    } label: {
                        if workspace.id == store.selectedId {
                            Label(workspace.name, systemImage: "checkmark")
                        } else {
                            Text(workspace.name)
                        }
                    }
                }
                Divider()
                Button {
                    showNewWorkspace = true
                } label: {
                    Label("New workspace", systemImage: "plus")
                }
                Button {
                    showInvitations = true
                } label: {
                    Label("Invitations", systemImage: "envelope")
                }
                if let workspace = store.selected, workspace.myRole != .owner {
                    Button(role: .destructive) {
                        confirmLeave = true
                    } label: {
                        Label("Leave \(workspace.name)", systemImage: "rectangle.portrait.and.arrow.right")
                    }
                }
            } label: {
                Image(systemName: "square.grid.2x2")
            }
        }
        ToolbarItem(placement: .topBarTrailing) {
            Button {
                showAccount = true
            } label: {
                Image(systemName: "person.crop.circle")
            }
        }
    }
}
