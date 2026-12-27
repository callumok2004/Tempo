using System.Diagnostics;

namespace Tempo.Voice.Speech;

internal sealed class Crew(int most, Action<int> work) : IThreadPoolWorkItem
{
	private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(2);

	private int _joined;
	private int _size;
	private int _arrived;
	private int _round;

	public (int First, int Last) Share(int total, int worker) => ((int)((long)total * worker / _size), (int)((long)total * (worker + 1) / _size));

	public void Run() {
		_size = 0;
		Volatile.Write(ref _joined, 1);

		for (int i = 1; i < most; i++) ThreadPool.UnsafeQueueUserWorkItem(this, false);

		long called = Stopwatch.GetTimestamp();
		SpinWait spinner = default;

		while (Volatile.Read(ref _joined) < most && Stopwatch.GetElapsedTime(called) < Patience) spinner.SpinOnce(-1);

		Volatile.Write(ref _size, Interlocked.Exchange(ref _joined, 0));
		work(0);
		Meet();
	}

	public void Meet() {
		int size = _size;
		int round = Volatile.Read(ref _round);

		if (Interlocked.Increment(ref _arrived) == size) {
			_arrived = 0;
			Volatile.Write(ref _round, round + 1);
			return;
		}

		SpinWait spinner = default;

		while (Volatile.Read(ref _round) == round) spinner.SpinOnce(-1);
	}

	void IThreadPoolWorkItem.Execute() {
		int worker = Join();

		if (worker == 0) return;

		SpinWait spinner = default;

		while (Volatile.Read(ref _size) == 0) spinner.SpinOnce(-1);

		work(worker);
		Meet();
	}

	private int Join() {
		int joined = Volatile.Read(ref _joined);

		while (joined > 0 && joined < most) {
			int seen = Interlocked.CompareExchange(ref _joined, joined + 1, joined);

			if (seen == joined) return joined;

			joined = seen;
		}

		return 0;
	}
}
