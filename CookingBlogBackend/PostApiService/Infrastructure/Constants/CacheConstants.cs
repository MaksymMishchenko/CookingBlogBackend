namespace PostApiService.Infrastructure.Constants
{
    public static class CacheConstants
    {
        public const string AllCategoriesKey = "categories:all";
        public static string PostBySlug(string categorySlug, string postSlug)
            => $"posts:slug:{categorySlug}:{postSlug}";

        public static class Ttl
        {
            public static readonly TimeSpan Categories = TimeSpan.FromMinutes(30);
            public static readonly TimeSpan PostDetails = TimeSpan.FromMinutes(15);
        }
    }
}
