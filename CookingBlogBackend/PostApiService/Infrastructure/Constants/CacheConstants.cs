namespace PostApiService.Infrastructure.Constants
{
    public static class CacheConstants
    {
        public const string AllCategoriesKey = "categories:all";
        public static string PostBySlug(string categorySlug, string postSlug)
            => $"posts:slug:{categorySlug}:{postSlug}";

        public static string PublicPostsPaged(
            string? categorySlug,
            int pageNumber,
            int pageSize)
        {
            var cat = string.IsNullOrWhiteSpace(categorySlug)
                ? "all"
                : categorySlug.Trim().ToLowerInvariant();

            return $"posts:paged:cat={cat}:p={pageNumber}:s={pageSize}";
        }

        public static class Ttl
        {
            public static readonly TimeSpan Categories = TimeSpan.FromMinutes(30);
            public static readonly TimeSpan PostDetails = TimeSpan.FromMinutes(15);
            public static readonly TimeSpan PublicPostsPaged = TimeSpan.FromMinutes(3);
        }
    }
}
