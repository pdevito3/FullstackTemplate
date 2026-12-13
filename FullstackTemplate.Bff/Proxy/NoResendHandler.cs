namespace FullstackTemplate.Bff.Proxy;

/// <summary>
/// Keeps <see cref="SocketsHttpHandler"/> from sending a POST or a PATCH to the API again. When a reused connection
/// ends with no response, the handler sends the request again, up to three times, if it has no content or still waits
/// for <c>100 Continue</c>. It cannot know whether the API ran the request. YARP gives a request with no body no
/// content. An empty content sends the same <c>Content-Length: 0</c>, and without <c>Expect: 100-continue</c> the body
/// goes at once. GET, HEAD, OPTIONS, TRACE, PUT, and DELETE are idempotent, so a resend of them is safe (RFC 9110
/// section 9.2.2).
/// </summary>
internal sealed class NoResendHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private static readonly HashSet<HttpMethod> IdempotentMethods =
        [HttpMethod.Get, HttpMethod.Head, HttpMethod.Options, HttpMethod.Trace, HttpMethod.Put, HttpMethod.Delete];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!IdempotentMethods.Contains(request.Method))
        {
            request.Content ??= new ByteArrayContent([]);
            request.Headers.ExpectContinue = false;
        }

        return base.SendAsync(request, cancellationToken);
    }
}
