namespace PostApiService.Infrastructure.Constants
{
    public static class CacheConstants
    {
        public const string AllCategoriesKey = "categories:all";

        public static class Ttl
        {
            public static readonly TimeSpan Categories = TimeSpan.FromMinutes(30);
        }
    }
}
