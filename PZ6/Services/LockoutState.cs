using System;

namespace PZ6.Services
{
    public static class LockoutState
    {
        public static DateTime LockoutEndTime { get; set; } = DateTime.MinValue;
        public static int LockoutLevel { get; set; } = 0;
    }
}