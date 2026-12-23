using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;

// Default settings of this client module: read by the WebApi's client-modules core module when the file is uploaded.
// Open to every signed-in user: what each one may do is decided by the API (payments.* permissions in the user's
// tenant), and the page shows its answer. The API is tenant-bound, so sign in to a tenant to use it.
[assembly: ClientModule(Name = "Payments", Layout = "default", RoutePrefixes = new[] { "payments" },
    Dependencies = new[] { "WebApi.Modules.Payments.Client" }, Styles = new[] { "payments.css" })]

// Its entries in the main menu (a Lucide icon name each); the titles are English, i18n/ar.json translates them.
[assembly: MenuLink("payments", "Payments", "payments", Icon = "credit-card", Order = 50)]
[assembly: MenuLink("payments-reconciliation", "Reconciliation", "payments/reconciliation", Icon = "scale", Order = 51)]
[assembly: MenuLink("payments-housekeeping", "Upkeep", "payments/housekeeping", Icon = "settings", Order = 52)]
