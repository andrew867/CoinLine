# Card authorization destination diagnostics

Recognized synthetic card requests with no destination now record `destination_missing`. Recognized requests whose destination has an unsupported length record `destination_not_supported`. Invalid request shapes, formatting, terminators and fixture credentials retain `fixture_not_recognized`.

Both built-in providers retain their existing declines and require a complete supported destination before selecting a route or quote. The audit stores the reason and actual call sequence for a recognized request, while retaining protected-field redaction. No bank reservation is requested for these incomplete requests.

Two actual PostgreSQL/TCP integration cases passed, covering the synthetic ledger and ShadyBank providers. They exercise empty and incomplete destinations, invalid credentials with an empty destination, unchanged destination-bearing approval, reconnect behavior and protected audit history. The ShadyBank case uses an HTTP fixture and verifies that the rejected requests make no merchant request.

This corrects diagnosis only. Card-first validation and the native positive-charge, bank-capture and retry workflow remain separate open qualification items.
