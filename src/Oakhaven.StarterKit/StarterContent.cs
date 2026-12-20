using Oakhaven.Core;

namespace Oakhaven.StarterKit;

public sealed record Quotation(string Text, string Credit);

public static class StarterContent
{
    private const string Views = "/Pages/Starter/";

    public static void AddSharedNotice(this PageDefinitionsBuilder cms)
    {
        cms.Content("notice", "Shared notice", new Field("message", "Message", "Notice", "textarea", true));
        cms.AllowChildren("notice");
        cms.Widget("notice", "Shared notice", Views + "_NoticeWidget.cshtml", [],
            sourceType: "notice", maximum: 1);
    }

    public static void AddQuotation(this PageDefinitionsBuilder cms) =>
        cms.Widget<Quotation>("quote", "Quotation", Views + "_QuoteWidget.cshtml", [
            new("quote", "Quotation", "Quote", "textarea", Required: true),
            new("credit", "Attribution", "Quote")
        ], data => new(data.Value("quote"), data.Value("credit")),
            quote => quote.Text.Length > 500 ? "Keep quotations to 500 characters." : null);

    public static void AddFaq(this PageDefinitionsBuilder cms)
    {
        cms.Content("faq", "Frequently asked questions", new Field("questions", "Questions", "FAQ",
            "repeater", Required: true, Children: [
                new("question", "Question", Required: true),
                new("answer", "Answer", Input: "textarea", Required: true)
            ]));
        cms.AllowChildren("faq");
        cms.Widget("faq", "Frequently asked questions", Views + "_Faq.cshtml", [], sourceType: "faq");
    }
}
