# Circus.Api

Runs one or more simulated venues over HTTP. Nothing here trades real instruments.

```
dotnet run --project src/Circus.Api
curl -H "Authorization: Bearer dev-alice" http://localhost:5080/v1/instruments
```

In development there is one venue with two companies, whose keys are `dev-alice` and `dev-bob`.
Outside development no venue is configured until you add one.

## Keys

Send a key as `Authorization: Bearer <key>`. A key belongs to one company in one venue, so requests
name neither, and there is no way to act for another company.

Configuration holds the SHA-256 of a key, never the key:

```
key=$(openssl rand -hex 32)
printf %s "$key" | sha256sum
```

Serve it over HTTPS anywhere but your own machine. The key is all that protects an account.

## Orders

| | |
| --- | --- |
| `GET /v1/instruments` | What this venue trades |
| `GET /v1/orders?symbol=` | Your open orders |
| `POST /v1/orders` | Place an order |
| `PATCH /v1/orders/{symbol}/{clientOrderId}` | Amend one, which gives it a new id |
| `DELETE /v1/orders/{symbol}/{clientOrderId}` | Cancel one |

```
curl http://localhost:5080/v1/orders -H "Authorization: Bearer dev-alice" -H "Content-Type: application/json" \
  -d '{"symbol":"DEMO","clientOrderId":"A1","side":"buy","quantity":5,"price":100}'
```

The answer is the order as it stands once the venue has finished with it, so an order that trades on
arrival comes back already filled. `clientOrderId` is yours to choose, up to 64 characters, and must be
unique per instrument for the trading day.

An error is a problem document whose `reason` is stable enough to act on:

| Status | When |
| --- | --- |
| 400 | The request contradicts itself or has a field that does not exist |
| 404 | No such instrument, or no such order (`orderNotInBook`) |
| 409 | That id is taken, or the order has already finished |
| 422 | The venue refused it, for example `marketClosed` or `invalidPriceIncrement` |
| 503 | The venue is busy (`venueBusy`, safe to retry) or not running (`venueStopped`) |

## Streaming

Open a WebSocket at `/v1/stream`. Send your key in the `Authorization` header or, from a browser, as the
first message:

```json
{"type": "authenticate", "apiKey": "dev-alice"}
```

Then subscribe to what you want:

```json
{"type": "subscribe", "channel": "marketData", "symbol": "DEMO"}
{"type": "subscribe", "channel": "orders"}
```

Each subscription answers with a snapshot (`marketSnapshot` or `ordersSnapshot`) and then updates
(`marketUpdate` or `ordersUpdate`). Both carry a `sequence`. The first update after a snapshot is one
more than it, and each one after that is one more again. If you ever see a gap, unsubscribe and subscribe
again for a fresh snapshot.

In a `depth` update each level says what that price now holds. A quantity of zero means the level is gone.

`orders` covers your own company in every instrument. Nobody else's orders ever appear on it.

A client that falls too far behind is disconnected with the reason `too slow`, not sent a stream with
holes in it. Reconnect and carry on from the new snapshot. `Stream:QueueCapacity` sets how many messages
may wait for one client, 1024 unless you change it.
