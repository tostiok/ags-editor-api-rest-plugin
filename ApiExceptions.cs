using System;

namespace AgsRestApi
{
    // Domain errors, typed so the HTTP layer can pick a status code without
    // guessing. Before these existed, everything was a plain
    // InvalidOperationException and RestRouter inferred the status by looking
    // for substrings inside the message - which quietly broke as soon as a
    // message was reworded or translated.
    //
    // They all derive from InvalidOperationException so that any older code
    // (or caller) still catching that type keeps working unchanged.

    // The requested resource does not exist -> 404.
    internal class NotFoundException : InvalidOperationException
    {
        public NotFoundException(string message) : base(message) { }
    }

    // The resource already exists, or the operation collides with the current
    // state -> 409.
    internal class ConflictException : InvalidOperationException
    {
        public ConflictException(string message) : base(message) { }
    }

    // Missing, malformed or unusable arguments -> 400. This is also the
    // fallback for any untyped exception, so throwing it is only worth it when
    // the intent matters to a reader.
    internal class BadRequestException : InvalidOperationException
    {
        public BadRequestException(string message) : base(message) { }
    }
}
