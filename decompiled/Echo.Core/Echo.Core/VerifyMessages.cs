namespace Echo.Core;

public static class VerifyMessages
{
	public static string DescribeReason(string? reason)
	{
		return reason switch
		{
			"lodestone_unavailable" => "the Lodestone is busy - try again in a minute (your code is still valid).", 
			"code_not_found" => "code not found in your Lodestone bio yet - save the profile, wait a moment, then retry.", 
			"character_mismatch" => "that Lodestone character doesn't match who you're logged in as.", 
			"not_found" => "no Lodestone profile with that ID.", 
			"level_too_low" => "this character doesn't meet the level requirement yet.", 
			"character_too_new" => "this character is too new to verify yet.", 
			"banned" => "this account is disabled.", 
			"expired" => "the code expired - get a new one.", 
			"rate_limited" => "too many attempts for now - wait an hour, then click verify once.", 
			"no_pending_verification" => "this code is no longer active - get a new code first.", 
			"already_claimed" => "that Lodestone character is already verified by another account.", 
			null => "no response from the server.", 
			_ => reason.Replace('_', ' ') + ".", 
		};
	}

	public static string DescribeStartError(string? error)
	{
		switch (error)
		{
		default:
			if (!(error == "unreachable"))
			{
				return "Could not start verification (" + error.Replace('_', ' ') + ").";
			}
			goto case null;
		case "rate_limited":
			return "Too many verification attempts for now - wait an hour and try again.";
		case "already_claimed":
			return "That Lodestone character is already verified by another Echo account.";
		case "banned":
			return "This account is disabled.";
		case "protocol_too_old":
			return "The server requires a newer Echo - please update the plugin.";
		case "bad_lodestone_id":
			return "That Lodestone ID doesn't look right - use the number from your Lodestone profile URL, digits only.";
		case "bad_content_id":
		case "bad_world_name":
		case "bad_character_name":
			return "Could not read your character cleanly - try again in a moment.";
		case "not_registered":
			return "Not registered with the server yet - Echo registers automatically on its first upload; play for a minute and try again.";
		case null:
			return "The server did not respond - try again in a minute. Note: free-trial characters have no Lodestone profile and cannot verify.";
		}
	}
}
