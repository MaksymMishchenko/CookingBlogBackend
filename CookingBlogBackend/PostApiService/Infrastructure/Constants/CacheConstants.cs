using System.Globalization;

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

        public static string CommentsVersion(int postId) =>
            $"comments:post:{postId}:ver";

        public static string CommentsByPost(int postId, long version, int? lastId, int pageSize) =>
            string.Create(
                CultureInfo.InvariantCulture,
                $"comments:post:{postId}:v={version}:last={lastId ?? 0}:s={pageSize}");

        public static class Ttl
        {
            public static readonly TimeSpan Categories = TimeSpan.FromMinutes(30);
            public static readonly TimeSpan PostDetails = TimeSpan.FromMinutes(15);
            public static readonly TimeSpan PublicPostsPaged = TimeSpan.FromMinutes(3);
            public static readonly TimeSpan CommentsByPost = TimeSpan.FromMinutes(3);
            public static readonly TimeSpan CommentsVersion = TimeSpan.FromHours(24);
        }
    }
}