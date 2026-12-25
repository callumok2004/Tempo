namespace Tempo.Shell.Services;

public sealed class Debounce(Action work, int delayMs)
{
	private readonly Timer _timer = new(_ => Host.Post(work));

	public void Restart() => _timer.Change(delayMs, Timeout.Infinite);
}
