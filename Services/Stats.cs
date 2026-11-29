namespace Mikos_Lab.Services;

public static class Stats
{
    // 41 of 50 -> 82
    public static int Percent(int part, int total) =>
        total == 0 ? 0 : (int)Math.Round(100.0 * part / total);

    // works whether accuracy is stored as 0.87 or as 87
    public static int AccuracyPercent(double accuracy) =>
        (int)Math.Round(accuracy <= 1 ? accuracy * 100 : accuracy);
}