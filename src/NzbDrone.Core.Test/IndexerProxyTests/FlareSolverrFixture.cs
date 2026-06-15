using System.Net;
using System.Text;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Cloud;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.IndexerProxies;
using NzbDrone.Core.IndexerProxies.FlareSolverr;
using NzbDrone.Core.Test.Framework;
using FlareSolverrProxy = NzbDrone.Core.IndexerProxies.FlareSolverr.FlareSolverr;

namespace NzbDrone.Core.Test.IndexerProxyTests
{
    [TestFixture]
    public class FlareSolverrFixture : CoreTest<FlareSolverrProxy>
    {
        private const string IndexerUrl = "https://indexer.example.com/feed";
        private const string SolvedHtml = "<html><body>solved by flaresolverr</body></html>";

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());
            Mocker.SetConstant<IProwlarrCloudRequestBuilder>(new ProwlarrCloudRequestBuilder());

            Subject.Definition = new IndexerProxyDefinition
            {
                Settings = new FlareSolverrSettings
                {
                    Host = "http://localhost:8191/",
                    RequestTimeout = 60
                }
            };

            GivenFlareSolverrSolves();
        }

        private void GivenFlareSolverrSolves(string solutionResponse = SolvedHtml)
        {
            var flareResponse = new
            {
                status = "ok",
                message = "Challenge solved!",
                solution = new
                {
                    url = IndexerUrl,
                    status = "200",
                    response = solutionResponse,
                    userAgent = "Mozilla/5.0 (Test) FlareSolverr",
                    cookies = new[] { new { name = "cf_clearance", value = "abc123" } }
                }
            };

            var json = flareResponse.ToJson();

            Mocker.GetMock<IHttpClient>()
                  .Setup(s => s.Execute(It.Is<HttpRequest>(r => r.Url.Host == "localhost")))
                  .Returns<HttpRequest>(r => new HttpResponse(r, new HttpHeader(), new CookieCollection(), Encoding.UTF8.GetBytes(json), statusCode: HttpStatusCode.OK));
        }

        private void GivenReplayResponse(HttpStatusCode statusCode, string content)
        {
            Mocker.GetMock<IHttpClient>()
                  .Setup(s => s.Execute(It.Is<HttpRequest>(r => r.Url.Host == "indexer.example.com")))
                  .Returns<HttpRequest>(r => new HttpResponse(r, new HttpHeader(), new CookieCollection(), content, statusCode: statusCode));
        }

        private static HttpResponse GivenCloudflareProtectedResponse()
        {
            var request = new HttpRequest(IndexerUrl);

            var headers = new HttpHeader();
            headers.Add("server", "cloudflare");

            return new HttpResponse(request, headers, new CookieCollection(), "<html><head><title>Just a moment...</title></head></html>", statusCode: HttpStatusCode.Forbidden);
        }

        [Test]
        public void should_fall_back_to_solved_html_when_replay_is_blocked_at_origin()
        {
            GivenReplayResponse(HttpStatusCode.Forbidden, "<html><head><title>403 Forbidden</title></head></html>");

            var result = Subject.PostResponse(GivenCloudflareProtectedResponse());

            result.StatusCode.Should().Be(HttpStatusCode.OK);
            result.Content.Should().Be(SolvedHtml);
        }

        [Test]
        public void should_return_replay_response_when_replay_succeeds()
        {
            GivenReplayResponse(HttpStatusCode.OK, "<html><body>real page</body></html>");

            var result = Subject.PostResponse(GivenCloudflareProtectedResponse());

            result.StatusCode.Should().Be(HttpStatusCode.OK);
            result.Content.Should().Be("<html><body>real page</body></html>");
        }

        [Test]
        public void should_not_fall_back_when_solution_response_is_empty()
        {
            GivenFlareSolverrSolves(solutionResponse: string.Empty);
            GivenReplayResponse(HttpStatusCode.Forbidden, "<html><head><title>403 Forbidden</title></head></html>");

            var result = Subject.PostResponse(GivenCloudflareProtectedResponse());

            result.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        [Test]
        public void should_return_original_response_when_not_cloudflare_protected()
        {
            var request = new HttpRequest(IndexerUrl);
            var response = new HttpResponse(request, new HttpHeader(), new CookieCollection(), "<html><body>plain</body></html>", statusCode: HttpStatusCode.OK);

            var result = Subject.PostResponse(response);

            result.Content.Should().Be("<html><body>plain</body></html>");
            Mocker.GetMock<IHttpClient>().Verify(s => s.Execute(It.IsAny<HttpRequest>()), Times.Never());
        }
    }
}
