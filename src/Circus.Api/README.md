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
