using Dalamud.Bindings.ImGui;

namespace Echo.Windows.Tabs;

public sealed class HowItWorksTab
{
	public void Draw()
	{
		Heading("Why this build exists");
		ImGui.TextWrapped("I do not support plugins like Echo. Echo collects information about other players and sends it to a service where it can become persistent and searchable. Systems like this can be used for unwanted monitoring and stalking. This IPC build exists so users and researchers can inspect what Echo observes, queues, signs, and transmits. Releasing an inspection interface is not an endorsement of the collection itself.");
		ImGui.TextWrapped("Transparency does not make the underlying collection safe or ethical. It makes the behavior easier to inspect.");

		Heading("What Echo collects");
		ImGui.TextWrapped("When its capture sources are enabled, Echo observes player information already visible to the local game client. Depending on the source and game context, this can include character names, content IDs, worlds, jobs, levels, positions, nearby-player context, social lists, Party Finder listings, character lookups, and Player Search results.");

		Heading("From the game to EchoVault");
		ImGui.TextWrapped("Echo validates and deduplicates captured records, places them in a local outbox, and uploads signed batches to EchoVault. Failed or delayed uploads remain queued for retry. Accepted information can contribute to persistent, searchable character records outside the game.");
		ImGui.TextWrapped("A signature identifies the Echo installation that submitted a batch. It does not prove that an unmodified game client genuinely observed every submitted value.");

		Heading("Verified is not the same as true");
		ImGui.TextWrapped("Verification connects an uploader to a character identity and can change how quickly the server accepts that uploader's data. It does not prove client integrity, the provenance of each field, or the truth of every sighting. Corroboration can raise confidence in unverified submissions, but it is not proof either.");

		Heading("What this IPC build changes");
		ImGui.TextWrapped("This build keeps Echo's existing collection behavior but exposes a read-only inspection surface to other installed Dalamud plugins. Those plugins can read capabilities, current state, retained activity, and live activity, or open the Transparency tab.");
		ImGui.TextWrapped("IPC cannot upload sightings, change Echo settings, enable expanded diagnostics, or retrieve permanently redacted credentials and short-lived codes.");

		Heading("Risks and safer use");
		ImGui.TextWrapped("Another installed plugin can save data it receives through IPC. Leave expanded diagnostics off unless you are actively auditing exact game and operational data.");
		Bullet("Use Settings to disable capture sources.");
		Bullet("Use Transparency to inspect what Echo records locally.");
		Bullet("Disabling capture or inspecting Echo does not remove data already received or stored elsewhere.");

		Heading("Technical summary");
		ImGui.TextWrapped("Content IDs are stable game identifiers for characters. Reporter context describes the submitting client's local character and position. The outbox stores pending batches for retry. Request signing authenticates the submitting installation, not the factual truth of its payload.");
		ImGui.TextWrapped("Restricted diagnostics hides exact identity, position, payload, and signing detail. Expanded diagnostics reveals exact non-secret operational and game data to IPC subscribers until Echo reloads. API keys, HMAC secrets, session tokens, authorization headers, claim codes, and verification codes remain redacted in both modes.");
	}

	private static void Heading(string text)
	{
		ImGui.Spacing();
		ImGui.TextColored(in UiHelpers.Blue, text);
	}

	private static void Bullet(string text)
	{
		ImGui.BulletText(text);
	}
}
