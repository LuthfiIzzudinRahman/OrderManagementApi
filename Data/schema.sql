CREATE TABLE dbo.Products (
    Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    Name NVARCHAR(200) NOT NULL,
    StockQuantity INT NOT NULL,
    Price DECIMAL(18,2) NOT NULL,
    CONSTRAINT CK_Products_Stock_NonNegative CHECK (StockQuantity >= 0)
);
CREATE TABLE dbo.Orders (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
    CustomerId INT NOT NULL,
    ShippingAddress NVARCHAR(500) NOT NULL,
    Status NVARCHAR(20) NOT NULL,
    TotalAmount DECIMAL(18,2) NOT NULL,
    CreatedAtUtc DATETIME2 NOT NULL,
    UpdatedAtUtc DATETIME2 NOT NULL,
    RowVersion ROWVERSION NOT NULL
);
CREATE INDEX IX_Orders_CustomerId_CreatedAtUtc ON dbo.Orders(CustomerId, CreatedAtUtc);
CREATE TABLE dbo.OrderItems (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_OrderItems PRIMARY KEY,
    OrderId UNIQUEIDENTIFIER NOT NULL,
    ProductId INT NOT NULL,
    Quantity INT NOT NULL,
    UnitPrice DECIMAL(18,2) NOT NULL,
    CONSTRAINT FK_OrderItems_Orders FOREIGN KEY (OrderId) REFERENCES dbo.Orders(Id),
    CONSTRAINT FK_OrderItems_Products FOREIGN KEY (ProductId) REFERENCES dbo.Products(Id),
    CONSTRAINT CK_OrderItems_Quantity_Positive CHECK (Quantity > 0)
);
CREATE TABLE dbo.IdempotencyRecords (
    Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_IdempotencyRecords PRIMARY KEY,
    [Key] NVARCHAR(200) NOT NULL,
    RequestHash NVARCHAR(64) NOT NULL,
    OrderId UNIQUEIDENTIFIER NULL,
    CreatedAtUtc DATETIME2 NOT NULL,
    CONSTRAINT FK_IdempotencyRecords_Orders FOREIGN KEY (OrderId) REFERENCES dbo.Orders(Id)
);
CREATE UNIQUE INDEX UX_IdempotencyRecords_Key ON dbo.IdempotencyRecords([Key]);
GO
-- Development seed data (run once; remove/comment out for production)
INSERT INTO dbo.Products (Name, StockQuantity, Price) VALUES
(N'Product X', 15, 125000.00),
(N'Product Y', 50, 75000.00),
(N'Product Z', 100, 25000.00);
GO
