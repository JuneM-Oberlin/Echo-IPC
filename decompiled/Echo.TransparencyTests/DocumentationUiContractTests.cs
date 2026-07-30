namespace Echo.TransparencyTests;

public sealed class DocumentationUiContractTests
{
	private static readonly string Root = Path.GetFullPath(
		Path.Combine(AppContext.BaseDirectory, "../../../.."));

	[Fact]
	public void How_it_works_tab_is_registered_after_dashboard_with_critical_commentary()
	{
		string mainTab = Read("Echo/Echo.Windows/MainTab.cs");
		string plugin = Read("Echo/Echo/Plugin.cs");
		string help = Read("Echo/Echo.Windows.Tabs/HowItWorksTab.cs");

		Assert.Contains("HowItWorks", mainTab, StringComparison.Ordinal);

		int dashboard = plugin.IndexOf("(MainTab.Dashboard, \"Dashboard\"", StringComparison.Ordinal);
		int how = plugin.IndexOf("(MainTab.HowItWorks, \"How it works\"", StringComparison.Ordinal);
		int progress = plugin.IndexOf("(MainTab.Progress, \"Progress\"", StringComparison.Ordinal);
		Assert.True(dashboard >= 0 && dashboard < how && how < progress);

		Assert.Contains("I do not support plugins like Echo.", help, StringComparison.Ordinal);
		Assert.Contains("Releasing an inspection interface is not an endorsement", help, StringComparison.Ordinal);
		Assert.Contains("Verified is not the same as true", help, StringComparison.Ordinal);
		Assert.Contains("another installed plugin can save data", help, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("does not remove data already received or stored elsewhere", help, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void Ipc_reference_explains_access_modes_limits_and_all_existing_channels()
	{
		string source = Read("Echo/Echo.Windows.Tabs/TransparencyTab.cs");

		foreach (string channel in new[]
		{
			"GetCapabilitiesChannel",
			"GetSnapshotChannel",
			"GetEventsChannel",
			"EventChannel",
			"OpenUiChannel",
		})
		{
			Assert.Contains($"TransparencyIpcBridge.{channel}", source, StringComparison.Ordinal);
		}

		Assert.Contains("IPC lets one installed Dalamud plugin communicate with another", source, StringComparison.Ordinal);
		Assert.Contains("Restricted mode", source, StringComparison.Ordinal);
		Assert.Contains("Expanded mode", source, StringComparison.Ordinal);
		Assert.Contains("can save data it receives", source, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("IPC cannot upload sightings", source, StringComparison.Ordinal);
		Assert.Contains("cannot enable expanded diagnostics", source, StringComparison.Ordinal);
		Assert.Contains("permanently redacted", source, StringComparison.OrdinalIgnoreCase);
	}

	private static string Read(string relativePath) =>
		File.ReadAllText(Path.Combine(Root, relativePath));
}
