using Oakhaven.Core;

namespace Oakhaven.Delivery;

public sealed record PublishedPage(string Type, int? ParentId, Document Content);
public sealed record PageLink(string Path, string Title);
public sealed record SiteView(string Type, Document Content, string Banner, IReadOnlyList<PageLink> Links);

public interface IPublishedPageStore
{
    PublishedPage? ByPath(string path);
    PublishedPage? ById(int id);
    IReadOnlyList<PageLink> Navigation();
}

public interface IPublishedPages
{
    SiteView? Get(string path);
}

public interface IPagePreview
{
    SiteView Build(string type, int? parentId, Document content);
}

public sealed class PublishedPages(IPublishedPageStore store, PageViewBuilder views) : IPublishedPages
{
    public SiteView? Get(string path)
    {
        var page = store.ByPath("/" + path.Trim('/').ToLowerInvariant());
        return page is null ? null : views.Build(page.Type, page.ParentId, page.Content);
    }
}

// The editor supplies the working document. All shared inputs come from published revisions.
public sealed class PageViewBuilder(IPublishedPageStore store) : IPagePreview
{
    public SiteView Build(string type, int? parentId, Document content)
    {
        var banner = content;
        while (banner.BannerMode == "inherit" && parentId is int id && store.ById(id) is { } ancestor)
        {
            banner = ancestor.Content;
            parentId = ancestor.ParentId;
        }

        return new(type, content, banner.BannerMode == "custom" ? banner.Banner : "", store.Navigation());
    }
}
