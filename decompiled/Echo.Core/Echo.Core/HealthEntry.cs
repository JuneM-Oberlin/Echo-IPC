using System;

namespace Echo.Core;

public sealed record HealthEntry(DateTimeOffset At, string Description, bool Recovered);
