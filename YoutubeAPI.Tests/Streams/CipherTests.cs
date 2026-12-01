using YoutubeAPI.Infrastructure.Cipher;
using Xunit;

namespace YoutubeAPI.Tests.Streams;

public class CipherTests
{
    [Fact]
    public void SwapCipherOperationSwapsCorrectCharacters()
    {
        var op = new SwapCipherOperation(3);
        // "abcdef" -> swap index 0 and 3 ('a' and 'd') -> "dbcaef"
        var result = op.Decipher("abcdef");
        Assert.Equal("dbcaef", result);
    }

    [Fact]
    public void SpliceCipherOperationRemovesLeadingCharacters()
    {
        var op = new SpliceCipherOperation(2);
        // "abcdef" -> skip 2 -> "cdef"
        var result = op.Decipher("abcdef");
        Assert.Equal("cdef", result);
    }

    [Fact]
    public void ReverseCipherOperationReversesString()
    {
        var op = new ReverseCipherOperation();
        var result = op.Decipher("abcdef");
        Assert.Equal("fedcba", result);
    }

    [Fact]
    public void CipherManifestAppliesOperationsInOrder()
    {
        var ops = new ICipherOperation[]
        {
            new ReverseCipherOperation(), // "abcdef" -> "fedcba"
            new SpliceCipherOperation(1),  // "fedcba" -> "edcba"
            new SwapCipherOperation(2)    // "edcba" -> swap index 0 and 2 ('e' and 'c') -> "cdeba"
        };

        var manifest = new CipherManifest("20759", ops);
        Assert.Equal("20759", manifest.SignatureTimestamp);
        var result = manifest.Decipher("abcdef");
        Assert.Equal("cdeba", result);
    }

    [Fact]
    public void PlayerSourceExtractsManifestFromSampleJavaScript()
    {
        const string sampleJs = """
            var ab = {
                xy: function(a, b) { var c = a[0]; a[0] = a[b % a.length]; a[b % a.length] = c },
                yz: function(a, b) { a.splice(0, b) },
                zx: function(a) { a.reverse() }
            };
            var sigFunc = function(a) {
                a = a.split("");
                ab.zx(a, 0);
                ab.yz(a, 2);
                ab.xy(a, 3);
                return a.join("");
            };
            var signatureTimestamp = 19999;
            """;

        var playerSource = PlayerSource.Parse(sampleJs);
        var manifest = playerSource.CipherManifest;

        Assert.NotNull(manifest);
        Assert.Equal("19999", manifest.SignatureTimestamp);
        Assert.Equal(3, manifest.Operations.Count);
        Assert.IsType<ReverseCipherOperation>(manifest.Operations[0]);
        Assert.IsType<SpliceCipherOperation>(manifest.Operations[1]);
        Assert.IsType<SwapCipherOperation>(manifest.Operations[2]);

        // Test decipher on input "abcdefgh"
        // 1. reverse: "hgfedcba"
        // 2. splice 2: "fedcba"
        // 3. swap 3: 'f' and 'c' -> "cedfba"
        var deciphered = manifest.Decipher("abcdefgh");
        Assert.Equal("cedfba", deciphered);
    }

    [Fact]
    public void JsCipherEvaluatorDetectsAvailableEngine()
    {
        Assert.True(JsCipherEvaluator.IsAvailable);
    }

    [Fact]
    public void JsCipherEvaluatorDeciphersSignatureAndN()
    {
        if (!JsCipherEvaluator.IsAvailable) return;
        const string sampleJs = """
            var _yt_player = {};
            (function(g) {
                var window = this;
                om = function(a, b, c) {
                    a = new g.ch(a, !0);
                    a.set("alr", "yes");
                    return a;
                };
                g.ch = function(u, b) {
                    this.params = {};
                    this.set = function(k, v) { this.params[k] = v; };
                    this.get = function(k) { return this.params[k]; };
                    this.transform = function() {
                        if (this.params["s"]) this.params["s"] = "deciphered_" + this.params["s"];
                        if (this.params["n"]) this.params["n"] = "deciphered_" + this.params["n"];
                    };
                };
            })(_yt_player);
            """;

        var (sig, n) = JsCipherEvaluator.Decipher(sampleJs, "my_sig", "my_n");
        Assert.Equal("deciphered_my_sig", sig);
        Assert.Equal("deciphered_my_n", n);
    }

    [Fact]
    public void JsCipherEvaluatorDecipherBatchHandlesVarBuilderCustomClassAndSpecialChars()
    {
        if (!JsCipherEvaluator.IsAvailable) return;
        const string sampleJs = """
            var _yt_player = {};
            (function(g) {
                var window = this;
                var buildUrl = function(a, b, c) {
                    a = new g.kP(a, !0);
                    a.set("alr", "yes");
                    return a;
                };
                g.kP = function(u, b) {
                    this.params = {};
                    this.set = function(k, v) { this.params[k] = v; };
                    this.get = function(k) { return this.params[k]; };
                    this.solve = function() {
                        if (this.params["s"]) this.params["s"] = "ok_" + this.params["s"];
                        if (this.params["n"]) this.params["n"] = "n_" + this.params["n"];
                    };
                };
            })(this._yt_player);
            """;

        var results = JsCipherEvaluator.DecipherBatch(
            sampleJs,
            [("sig\"1\\a", "n_tok1"), ("sig2", "n_tok1")]);

        Assert.Equal(2, results.Count);
        Assert.Equal("ok_sig\"1\\a", results[0].DecipheredSig);
        Assert.Equal("n_n_tok1", results[0].DecipheredN);
        Assert.Equal("ok_sig2", results[1].DecipheredSig);
        Assert.Equal("n_n_tok1", results[1].DecipheredN);
    }

    [Fact]
    public void JsCipherEvaluatorHandlesDefaultParamConstructorSolvedUrlBuilder()
    {
        if (!JsCipherEvaluator.IsAvailable) return;
        const string sampleJs = """
            var _yt_player = {};
            (function(g) {
                var window = this;
                g.LF = function(u, b) {
                    const parsed = new URL(u);
                    this.params = {};
                    for (const [k, v] of parsed.searchParams.entries()) {
                        this.params[k] = v;
                    }
                    if (this.params["n"]) {
                        this.params["n"] = "solvedN_" + this.params["n"];
                    }
                    this.set = function(k, v) { this.params[k] = v; };
                    this.get = function(k) { return this.params[k]; };
                };
                ZH=function(a,b="",c=""){a=new g.LF(a,!0);a.set("alr","yes");c&&(a.set(b,encodeURIComponent("solvedS_" + c)));return a};
            })(this._yt_player);
            """;

        var results = JsCipherEvaluator.DecipherBatch(
            sampleJs,
            [("A+B/C==", "nTok123")]);

        Assert.Single(results);
        Assert.Equal("solvedS_A+B/C==", results[0].DecipheredSig);
        Assert.Equal("solvedN_nTok123", results[0].DecipheredN);
    }
}
