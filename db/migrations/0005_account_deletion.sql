-- Pedidos de exclusão de conta: o código enviado por e-mail fica guardado como hash, com validade
-- e limite de tentativas. Só acrescenta; apagar a conta apaga o pedido junto.
CREATE TABLE IF NOT EXISTS accountdeletion (
    accountid bigint      PRIMARY KEY,
    codehash  varchar(64) NOT NULL,
    expiresat timestamptz NOT NULL,
    attempts  integer     NOT NULL DEFAULT 0,
    createdat timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fk_accountdeletion_account FOREIGN KEY (accountid) REFERENCES account (id) ON DELETE CASCADE
);
