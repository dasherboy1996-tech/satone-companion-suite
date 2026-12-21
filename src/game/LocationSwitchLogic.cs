using System;
using System.Collections.Generic;

public static class LocationSwitchLogic
{
    public static string Validate(bool isMyPace, bool inTransition, bool hasSchedule)
    {
        if (!isMyPace)
        {
            return "需要先切到 My Pace 模式。";
        }
        if (inTransition)
        {
            return "正在切换状态，稍等一下。";
        }
        if (!hasSchedule)
        {
            return "还没生成 My Pace 计划，稍等一下。";
        }
        return null;
    }

    public static string Label(int location)
    {
        switch (location)
        {
            case 0:
                return "书桌";
            case 1:
                return "床";
            case 2:
                return "楼梯间";
            default:
                return "未知地点";
        }
    }

    public static int RetargetBlock<T>(IList<T> phases, int blockIndex, int targetLocation,
        Func<T, int> getBlock, Func<T, int> getLocation, Func<T, int, T> withLocation)
    {
        if (phases == null || getBlock == null || getLocation == null || withLocation == null)
        {
            return 0;
        }
        int changed = 0;
        for (int i = 0; i < phases.Count; i++)
        {
            T phase = phases[i];
            if (getBlock(phase) == blockIndex && getLocation(phase) != targetLocation)
            {
                phases[i] = withLocation(phase, targetLocation);
                changed++;
            }
        }
        return changed;
    }
}
