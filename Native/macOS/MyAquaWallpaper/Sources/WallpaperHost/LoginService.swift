import ServiceManagement

enum LoginService {
    static var status: String {
        switch SMAppService.mainApp.status {
        case .enabled: return "enabled"
        case .requiresApproval: return "requiresApproval"
        case .notRegistered: return "notRegistered"
        case .notFound: return "notFound"
        @unknown default: return "unknown"
        }
    }

    static func setEnabled(_ enabled: Bool) throws {
        let service = SMAppService.mainApp
        if enabled {
            guard service.status != .enabled && service.status != .requiresApproval else { return }
            do { try service.register() }
            catch { if service.status != .requiresApproval { throw error } }
        } else if service.status == .enabled || service.status == .requiresApproval { try service.unregister() }
    }

    static func openApprovalSettings() { SMAppService.openSystemSettingsLoginItems() }
}
