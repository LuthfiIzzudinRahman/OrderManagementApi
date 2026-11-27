# Quick API examples

Base URL: `https://localhost:xxxx`

## 1. Create order
`POST /api/orders`
Headers: `Content-Type: application/json`, `Idempotency-Key: order-customer-101-001`
```json
{
  "customerId": 101,
  "items": [
    { "productId": 1, "quantity": 2 },
    { "productId": 2, "quantity": 1 }
  ],
  "shippingAddress": "Jl. Merdeka No. 10, Bandung"
}
```

## 2. Get order
`GET /api/orders/{orderId}`

## 3. Filter and paginate
`GET /api/orders?status=Pending&customerId=101&page=1&pageSize=10`

## 4. Confirm order
`PATCH /api/orders/{orderId}/status`
```json
{ "status": "Confirmed" }
```

## 5. Cancel order
`POST /api/orders/{orderId}/cancel`

## 6. Test overselling manually
Seed Product X with stock 15 (schema seed does this). Send two POST requests concurrently, each requesting 10 units of Product X, and use two different Idempotency-Key values. Expected: one order succeeds, one gets 409 INSUFFICIENT_STOCK, final stock is 5.
