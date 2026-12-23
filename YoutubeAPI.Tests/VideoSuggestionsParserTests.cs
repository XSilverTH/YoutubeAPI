using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Tests;

public sealed class VideoSuggestionsParserTests
{
    private static readonly VideoId SourceVideoId = new("eyZEqSPeMwg");

    private const string FullPlayerJson = """
        {
          "playabilityStatus": { "status": "OK" },
          "videoDetails": { "videoId": "eyZEqSPeMwg", "title": "Source Video", "lengthSeconds": "600" },
          "cards": {
            "cardCollectionRenderer": {
              "headerText": { "simpleText": "From the creator" },
              "allowTeaserDismiss": true,
              "cards": [
                {
                  "cardRenderer": {
                    "cardId": "card-1",
                    "feature": "cards",
                    "teaser": {
                      "simpleCardTeaserRenderer": {
                        "message": { "simpleText": "Check out part 2" },
                        "prominent": true
                      }
                    },
                    "content": {
                      "videoInfoCardContentRenderer": {
                        "videoTitle": { "simpleText": "Part 2 Explained" },
                        "channelName": { "simpleText": "Veritasium" },
                        "viewCountText": { "simpleText": "1.2M views" },
                        "lengthString": { "simpleText": "12:34" },
                        "videoThumbnail": {
                          "thumbnails": [{ "url": "https://i.ytimg.com/vi/yE9v9rt6ziw/hqdefault.jpg", "width": 480, "height": 360 }]
                        },
                        "action": { "watchEndpoint": { "videoId": "yE9v9rt6ziw", "startTimeSeconds": 15 } }
                      }
                    },
                    "cueRanges": [
                      {
                        "startCardActiveMs": "10000",
                        "endCardActiveMs": "15000",
                        "teaserDurationMs": "8000",
                        "iconAfterTeaserMs": "4000"
                      }
                    ]
                  }
                }
              ]
            }
          },
          "endscreen": {
            "endscreenRenderer": {
              "startMs": "580000",
              "elements": [
                {
                  "endscreenElementRenderer": {
                    "id": "es-video",
                    "style": "VIDEO",
                    "title": { "simpleText": "Recommended Next" },
                    "left": 0.1,
                    "top": 0.2,
                    "width": 0.3,
                    "aspectRatio": 1.7777778,
                    "startMs": "580000",
                    "endMs": "600000",
                    "endpoint": { "watchEndpoint": { "videoId": "CTUqmUHvd2Y" } }
                  }
                },
                {
                  "endscreenElementRenderer": {
                    "id": "es-dynamic",
                    "style": "VIDEO",
                    "videoSelectionType": "BEST_FOR_VIEWER",
                    "title": { "simpleText": "Best for viewer" },
                    "startMs": "585000",
                    "endMs": "600000",
                    "endpoint": { "watchEndpoint": { "videoId": "TlB_eWDSMt4" } }
                  }
                }
              ]
            }
          },
          "annotations": [
            {
              "playerAnnotationsExpandedRenderer": {
                "annotationId": "promo-vid-1",
                "allowSwipeDismiss": true,
                "featuredVideo": {
                  "startTimeMs": "12000",
                  "endTimeMs": "22000",
                  "title": { "simpleText": "Featured Deep Dive" },
                  "thumbnails": {
                    "thumbnails": [{ "url": "https://i.ytimg.com/vi/LsoLEjrDogU/hqdefault.jpg", "width": 480, "height": 360 }]
                  },
                  "navigationEndpoint": { "watchEndpoint": { "videoId": "LsoLEjrDogU", "startTimeSeconds": 30 } }
                }
              }
            },
            {
              "playerAnnotationsExpandedRenderer": {
                "annotationId": "promo-pl-1",
                "allowSwipeDismiss": false,
                "featuredPlaylist": {
                  "startTimeMs": "20000",
                  "endTimeMs": "40000",
                  "promoTitle": { "simpleText": "Full Series Playlist" },
                  "thumbnail": {
                    "thumbnails": [{ "url": "https://i.ytimg.com/vi/rlI0ucCfCMs/hqdefault.jpg", "width": 480, "height": 360 }]
                  },
                  "navigationEndpoint": {
                    "watchEndpoint": {
                      "videoId": "rlI0ucCfCMs",
                      "playlistId": "PL9876543210fedcba9876543210fedcba",
                      "index": 1
                    }
                  }
                }
              }
            },
            {
              "playerAnnotationsExpandedRenderer": {
                "annotationId": "promo-ch-1",
                "allowSwipeDismiss": true,
                "featuredChannel": {
                  "startTimeMs": "5000",
                  "endTimeMs": "595000",
                  "channelName": { "simpleText": "Veritasium" },
                  "watermark": {
                    "thumbnails": [{ "url": "https://yt3.ggpht.com/watermark.png", "width": 150, "height": 150 }]
                  },
                  "navigationEndpoint": {
                    "browseEndpoint": { "browseId": "UCHnyfMqiRRG1u-2MsSQLbXA" }
                  }
                }
              }
            },
            {
              "playerAnnotationsExpandedRenderer": {
                "annotationId": "promo-ch-sub-fallback",
                "featuredChannel": {
                  "startTimeMs": "582000",
                  "endTimeMs": "598000",
                  "title": { "simpleText": "Sub Fallback Channel" },
                  "watermark": {
                    "thumbnails": [{ "url": "https://yt3.ggpht.com/watermark2.png", "width": 120, "height": 120 }]
                  },
                  "subscribeButton": {
                    "subscribeButtonRenderer": {
                      "channelId": "UC1234567890123456789012"
                    }
                  }
                }
              }
            }
          ]
        }
        """;

    private const string FullNextJson = """
        {
          "engagementPanels": [
            {
              "engagementPanelSectionListRenderer": {
                "targetId": "engagement-panel-structured-description",
                "content": {
                  "structuredDescriptionContentRenderer": {
                    "items": [
                      {
                        "videoDescriptionInfocardsSectionRenderer": {
                          "sectionTitle": { "simpleText": "Info cards" },
                          "infocards": [
                            {
                              "compactInfocardRenderer": {
                                "content": {
                                  "mediaLockupRenderer": {
                                    "title": "Description Infocard",
                                    "subtitle": "Bonus Video",
                                    "endpoint": { "watchEndpoint": { "videoId": "9bZkp7q19f0" } }
                                  }
                                }
                              }
                            }
                          ]
                        }
                      }
                    ]
                  }
                }
              }
            }
          ],
          "playerOverlays": {
            "playerOverlayRenderer": {
              "autonavToggle": {
                "autoplaySwitchButtonRenderer": {
                  "enabled": true
                }
              },
              "autoplay": {
                "playerOverlayAutoplayRenderer": {
                  "title": { "simpleText": "Up next" },
                  "videoId": "dQw4w9WgXcQ",
                  "videoTitle": { "simpleText": "Autoplay Next Video" },
                  "byline": {
                    "runs": [
                      {
                        "text": "Rick Astley",
                        "navigationEndpoint": {
                          "browseEndpoint": {
                            "browseId": "UC1234567890123456789012",
                            "canonicalBaseUrl": "/@RickAstleyYT"
                          }
                        }
                      }
                    ]
                  },
                  "background": {
                    "thumbnails": [{ "url": "https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg", "width": 480, "height": 360 }]
                  },
                  "lengthText": { "simpleText": "3:33" },
                  "publishedTimeText": { "simpleText": "1 year ago" },
                  "shortViewCountText": { "simpleText": "1.5B views" },
                  "countDownSecs": 10,
                  "countDownSecsForFullscreen": 5,
                  "preferImmediateRedirect": true,
                  "nextButton": {
                    "buttonRenderer": {
                      "navigationEndpoint": {
                        "watchEndpoint": {
                          "videoId": "dQw4w9WgXcQ",
                          "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u",
                          "index": 4,
                          "startTimeSeconds": 42
                        }
                      }
                    }
                  }
                }
              },
              "endScreen": {
                "watchNextEndScreenRenderer": {
                  "title": { "simpleText": "You may also like" },
                  "results": [
                    {
                      "endScreenVideoRenderer": {
                        "videoId": "yE9v9rt6ziw",
                        "title": { "simpleText": "After Video Mix Track" },
                        "thumbnail": {
                          "thumbnails": [{ "url": "https://i.ytimg.com/vi/yE9v9rt6ziw/hqdefault.jpg", "width": 480, "height": 360 }]
                        },
                        "shortBylineText": {
                          "runs": [
                            {
                              "text": "Music Channel",
                              "navigationEndpoint": { "browseEndpoint": { "browseId": "UCabcdefghijklmnopqrstuv" } }
                            }
                          ]
                        },
                        "lengthInSeconds": 245,
                        "publishedTimeText": { "simpleText": "3 weeks ago" },
                        "shortViewCountText": { "simpleText": "420K views" },
                        "navigationEndpoint": {
                          "watchEndpoint": {
                            "videoId": "yE9v9rt6ziw",
                            "playlistId": "RDeyZEqSPeMwg"
                          }
                        }
                      }
                    },
                    {
                      "endScreenPlaylistRenderer": {
                        "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u",
                        "title": { "simpleText": "After Video Course" },
                        "thumbnail": {
                          "thumbnails": [{ "url": "https://i.ytimg.com/vi/rlI0ucCfCMs/hqdefault.jpg", "width": 480, "height": 360 }]
                        },
                        "videoCount": { "simpleText": "42 videos" },
                        "longBylineText": {
                          "runs": [
                            {
                              "text": "Course Author",
                              "navigationEndpoint": { "browseEndpoint": { "browseId": "UCHnyfMqiRRG1u-2MsSQLbXA" } }
                            }
                          ]
                        },
                        "navigationEndpoint": {
                          "watchEndpoint": {
                            "videoId": "rlI0ucCfCMs",
                            "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u"
                          }
                        }
                      }
                    },
                    {
                      "endScreenPlaylistRenderer": {
                        "playlistId": "RDdQw4w9WgXcQ",
                        "title": { "simpleText": "Mix - After Video Radio" },
                        "videoCount": { "simpleText": "50+ videos" },
                        "navigationEndpoint": {
                          "watchEndpoint": {
                            "videoId": "dQw4w9WgXcQ",
                            "playlistId": "RDdQw4w9WgXcQ"
                          }
                        }
                      }
                    }
                  ]
                }
              }
            }
          },
          "contents": {
            "twoColumnWatchNextResults": {
              "autoplay": {
                "autoplay": {
                  "countDownSecs": 12,
                  "sets": [
                    {
                      "mode": "NORMAL",
                      "autoplayVideo": {
                        "watchEndpoint": {
                          "videoId": "dQw4w9WgXcQ",
                          "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u",
                          "index": 4,
                          "startTimeSeconds": 42
                        }
                      }
                    }
                  ]
                }
              },
              "secondaryResults": {
                "secondaryResults": {
                  "results": [
                    {
                      "relatedChipCloudRenderer": {
                        "content": {
                          "chipCloudRenderer": {
                            "chips": [
                              {
                                "chipCloudChipRenderer": {
                                  "text": { "simpleText": "All" },
                                  "isSelected": true,
                                  "navigationEndpoint": { "relatedChipCommand": {} }
                                }
                              },
                              {
                                "chipCloudChipRenderer": {
                                  "text": { "simpleText": "From Veritasium" },
                                  "isSelected": false,
                                  "navigationEndpoint": {
                                    "continuationCommand": { "token": "chip-token-creator" }
                                  }
                                }
                              },
                              {
                                "chipCloudChipRenderer": {
                                  "text": { "simpleText": "Physics" },
                                  "isSelected": false,
                                  "onTapCommand": {
                                    "continuationCommand": { "token": "chip-token-physics" }
                                  }
                                }
                              }
                            ]
                          }
                        }
                      }
                    },
                    { "adSlotRenderer": { "adSlotMetadata": {} } },
                    { "promotedSparklesWebRenderer": { "title": { "simpleText": "Buy Stuff" } } },
                    { "compactPromotedItemRenderer": { "title": { "simpleText": "Promoted" } } },
                    { "displayAdRenderer": { "titleText": { "simpleText": "Banner Ad" } } },
                    {
                      "lockupViewModel": {
                        "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
                        "contentId": "CTUqmUHvd2Y",
                        "metadata": {
                          "lockupMetadataViewModel": {
                            "title": { "content": "Modern Lockup Video" },
                            "metadata": {
                              "contentMetadataViewModel": {
                                "metadataRows": [
                                  { "metadataParts": [{ "text": { "content": "Veritasium" } }] },
                                  { "metadataParts": [{ "text": { "content": "950K views" } }, { "text": { "content": "5 days ago" } }] }
                                ]
                              }
                            }
                          }
                        },
                        "contentImage": {
                          "thumbnailViewModel": {
                            "image": {
                              "sources": [{ "url": "https://i.ytimg.com/vi/CTUqmUHvd2Y/hqdefault.jpg", "width": 480, "height": 360 }]
                            }
                          }
                        },
                        "rendererContext": {
                          "commandContext": {
                            "onTap": {
                              "innertubeCommand": {
                                "watchEndpoint": {
                                  "videoId": "CTUqmUHvd2Y",
                                  "playlistId": "RDeyZEqSPeMwg"
                                }
                              }
                            }
                          }
                        }
                      }
                    },
                    {
                      "lockupViewModel": {
                        "contentType": "LOCKUP_CONTENT_TYPE_SHORTS",
                        "contentId": "TlB_eWDSMt4",
                        "metadata": {
                          "lockupMetadataViewModel": {
                            "title": { "content": "Modern Lockup Short" }
                          }
                        }
                      }
                    },
                    {
                      "lockupViewModel": {
                        "contentType": "LOCKUP_CONTENT_TYPE_PLAYLIST",
                        "contentId": "PL1234567890abcdef1234567890abcdef",
                        "metadata": {
                          "lockupMetadataViewModel": {
                            "title": { "content": "Modern Lockup Playlist" },
                            "metadata": {
                              "contentMetadataViewModel": {
                                "metadataRows": [
                                  { "metadataParts": [{ "text": { "content": "Science Channel" } }] },
                                  { "metadataParts": [{ "text": { "content": "18 videos" } }] }
                                ]
                              }
                            }
                          }
                        },
                        "rendererContext": {
                          "commandContext": {
                            "onTap": {
                              "innertubeCommand": {
                                "watchEndpoint": {
                                  "videoId": "y1px8hBl7zg",
                                  "playlistId": "PL1234567890abcdef1234567890abcdef"
                                }
                              }
                            }
                          }
                        }
                      }
                    },
                    {
                      "lockupViewModel": {
                        "contentType": "LOCKUP_CONTENT_TYPE_MIX",
                        "contentId": "RDdQw4w9WgXcQ",
                        "metadata": {
                          "lockupMetadataViewModel": {
                            "title": { "content": "Mix - Modern Mix" }
                          }
                        },
                        "rendererContext": {
                          "commandContext": {
                            "onTap": {
                              "innertubeCommand": {
                                "watchEndpoint": {
                                  "videoId": "M7lc1UVf-VE",
                                  "playlistId": "RDdQw4w9WgXcQ"
                                }
                              }
                            }
                          }
                        }
                      }
                    },
                    {
                      "compactVideoRenderer": {
                        "videoId": "9bZkp7q19f0",
                        "title": { "simpleText": "Classic Compact Video" },
                        "longBylineText": {
                          "runs": [
                            {
                              "text": "Classic Creator",
                              "navigationEndpoint": { "browseEndpoint": { "browseId": "UC1234567890123456789012" } }
                            }
                          ]
                        },
                        "lengthText": { "simpleText": "4:12" },
                        "viewCountText": { "simpleText": "5.1B views" },
                        "navigationEndpoint": {
                          "watchEndpoint": {
                            "videoId": "9bZkp7q19f0",
                            "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u"
                          }
                        }
                      }
                    },
                    {
                      "compactPlaylistRenderer": {
                        "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u",
                        "title": { "simpleText": "Classic Compact Playlist" },
                        "videoCountShortText": { "simpleText": "12" },
                        "shortBylineText": { "simpleText": "Classic Curator" },
                        "navigationEndpoint": {
                          "watchEndpoint": {
                            "videoId": "fJ9rUzIMcZQ",
                            "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u"
                          }
                        }
                      }
                    },
                    {
                      "compactRadioRenderer": {
                        "playlistId": "RDeyZEqSPeMwg",
                        "title": { "simpleText": "Classic Mix Radio" },
                        "videoCountShortText": { "simpleText": "50+" },
                        "longBylineText": { "simpleText": "YouTube" },
                        "navigationEndpoint": {
                          "watchEndpoint": {
                            "videoId": "RgKAFK5djSk",
                            "playlistId": "RDeyZEqSPeMwg"
                          }
                        }
                      }
                    },
                    {
                      "compactMovieRenderer": {
                        "videoId": "kJQP7kiw5Fk",
                        "title": { "simpleText": "Classic Compact Movie" },
                        "lengthText": { "simpleText": "1:45:00" }
                      }
                    },
                    {
                      "reelShelfRenderer": {
                        "title": { "simpleText": "Related Shorts" },
                        "items": [
                          {
                            "reelItemRenderer": {
                              "videoId": "JGwWNGJdvx8",
                              "headline": { "simpleText": "Legacy Reel Short" },
                              "viewCountText": { "simpleText": "120K views" }
                            }
                          },
                          {
                            "shortsLockupViewModel": {
                              "entityId": "shorts-shelf-item-OPf0YbXqDm0",
                              "overlayMetadata": {
                                "primaryText": { "content": "Modern Shelf Short" },
                                "secondaryText": { "content": "2.4M views" }
                              },
                              "onTap": {
                                "innertubeCommand": {
                                  "reelWatchEndpoint": { "videoId": "OPf0YbXqDm0" }
                                }
                              }
                            }
                          },
                          {
                            "continuationItemRenderer": {
                              "trackingParams": "shelf-trk-ignored",
                              "continuationEndpoint": {
                                "continuationCommand": { "token": "shelf-internal-token-must-ignore" }
                              }
                            }
                          }
                        ]
                      }
                    },
                    {
                      "gridShelfViewModel": {
                        "header": {
                          "sectionHeaderViewModel": {
                            "headline": { "content": "More Shorts For You" }
                          }
                        },
                        "contents": [
                          {
                            "shortsLockupViewModel": {
                              "onTap": {
                                "innertubeCommand": {
                                  "reelWatchEndpoint": { "videoId": "60ItHLz5WEA" }
                                }
                              },
                              "overlayMetadata": {
                                "primaryText": { "content": "Grid Shelf Short" },
                                "secondaryText": { "content": "89K views" }
                              }
                            }
                          },
                          {
                            "continuationItemRenderer": {
                              "continuationEndpoint": {
                                "continuationCommand": { "token": "grid-shelf-internal-token-must-ignore" }
                              }
                            }
                          }
                        ]
                      }
                    },
                    {
                      "continuationItemRenderer": {
                        "trackingParams": "sidebar-trk-2",
                        "continuationEndpoint": {
                          "continuationCommand": { "token": "sidebar-page-2-token" }
                        }
                      }
                    }
                  ]
                }
              }
            }
          }
        }
        """;

    [Fact]
    public void ParseAllSuggestionSurfacesTogether()
    {
        using var playerDoc = JsonDocument.Parse(FullPlayerJson);
        using var nextDoc = JsonDocument.Parse(FullNextJson);

        var suggestions = VideoSuggestionsParser.Parse(SourceVideoId, playerDoc.RootElement, nextDoc.RootElement);

        Assert.Equal(SourceVideoId, suggestions.VideoId);

        // 1. Creator info cards (merged from player cardCollectionRenderer + watch-next description infocards)
        var cards = Assert.IsType<VideoCards>(suggestions.Cards);
        Assert.Equal("From the creator", cards.Header);
        Assert.True(cards.AllowTeaserDismiss);
        Assert.Equal(2, cards.Items.Count);
        Assert.Equal("Part 2 Explained", cards.Items[0].Title);
        Assert.Equal("Description Infocard", cards.Items[1].Title);

        // 2. Creator end screen
        var endScreen = Assert.IsType<VideoEndScreen>(suggestions.EndScreen);
        Assert.Equal(TimeSpan.FromSeconds(580), endScreen.Window.Start);
        Assert.Equal(2, endScreen.Elements.Count);
        Assert.Equal("CTUqmUHvd2Y", Assert.IsType<VideoDestination>(endScreen.Elements[0].Destination).Id.Value);
        var dynDest = Assert.IsType<RecommendedVideoDestination>(endScreen.Elements[1].Destination);
        Assert.Equal(VideoRecommendationKind.BestForViewer, dynDest.Selection);
        Assert.Equal("TlB_eWDSMt4", dynDest.SelectedVideoId?.Value);

        // 3. Featured promotions (video, playlist, channel with watermark + subscribeButton fallback)
        Assert.Equal(4, suggestions.FeaturedPromotions.Count);

        var promoVideo = suggestions.FeaturedPromotions[0];
        Assert.Equal(FeaturedPromotionKind.Video, promoVideo.Kind);
        Assert.Equal("promo-vid-1", promoVideo.Id);
        Assert.Equal("Featured Deep Dive", promoVideo.Title);
        Assert.True(promoVideo.AllowDismiss);
        Assert.Equal(TimeSpan.FromSeconds(12), promoVideo.Window.Start);
        Assert.Equal(TimeSpan.FromSeconds(22), promoVideo.Window.End);
        Assert.Single(promoVideo.Thumbnails);
        var promoVidDest = Assert.IsType<VideoDestination>(promoVideo.Destination);
        Assert.Equal("LsoLEjrDogU", promoVidDest.Id.Value);
        Assert.Equal(TimeSpan.FromSeconds(30), promoVidDest.Start);
        Assert.True(promoVideo.IsActiveAt(TimeSpan.FromSeconds(12)));
        Assert.True(promoVideo.IsActiveAt(TimeSpan.FromSeconds(21)));
        Assert.False(promoVideo.IsActiveAt(TimeSpan.FromSeconds(22)));

        var promoPlaylist = suggestions.FeaturedPromotions[1];
        Assert.Equal(FeaturedPromotionKind.Playlist, promoPlaylist.Kind);
        Assert.Equal("promo-pl-1", promoPlaylist.Id);
        Assert.Equal("Full Series Playlist", promoPlaylist.Title);
        Assert.False(promoPlaylist.AllowDismiss);
        var promoPlDest = Assert.IsType<PlaylistDestination>(promoPlaylist.Destination);
        Assert.Equal("PL9876543210fedcba9876543210fedcba", promoPlDest.Id.Value);
        Assert.Equal("rlI0ucCfCMs", promoPlDest.EntryVideoId?.Value);
        Assert.Equal(1, promoPlDest.Index);

        var promoChannel = suggestions.FeaturedPromotions[2];
        Assert.Equal(FeaturedPromotionKind.Channel, promoChannel.Kind);
        Assert.Equal("Veritasium", promoChannel.Title);
        Assert.Equal("https://yt3.ggpht.com/watermark.png", Assert.Single(promoChannel.Thumbnails).Url.AbsoluteUri);
        Assert.Equal("UCHnyfMqiRRG1u-2MsSQLbXA", Assert.IsType<ChannelDestination>(promoChannel.Destination).Id.Value);

        var promoChannelFallback = suggestions.FeaturedPromotions[3];
        Assert.Equal(FeaturedPromotionKind.Channel, promoChannelFallback.Kind);
        Assert.Equal("Sub Fallback Channel", promoChannelFallback.Title);
        Assert.Equal("UC1234567890123456789012", Assert.IsType<ChannelDestination>(promoChannelFallback.Destination).Id.Value);

        // 4. Autoplay
        var autoplay = Assert.IsType<AutoplaySuggestion>(suggestions.Autoplay);
        Assert.Equal("dQw4w9WgXcQ", autoplay.Video.Id.Value);
        Assert.Equal("Autoplay Next Video", autoplay.Video.Title);
        Assert.Equal("Rick Astley", autoplay.Video.Channel.Title);
        Assert.Equal("UC1234567890123456789012", autoplay.Video.Channel.Id.Value);
        Assert.Equal("@RickAstleyYT", autoplay.Video.Channel.Handle);
        Assert.Equal(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(33), autoplay.Video.Duration);
        Assert.Equal("1 year ago", autoplay.Video.PublishedText);
        Assert.Equal(1_500_000_000, autoplay.Video.Statistics.ViewCount);
        Assert.Equal("Up next", autoplay.Label);
        Assert.Equal(TimeSpan.FromSeconds(10), autoplay.Countdown);
        Assert.Equal(TimeSpan.FromSeconds(5), autoplay.FullscreenCountdown);
        Assert.Equal("PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u", autoplay.PlaylistId?.Value);
        Assert.Equal(4, autoplay.PlaylistIndex);
        Assert.Equal(TimeSpan.FromSeconds(42), autoplay.StartOffset);
        Assert.True(autoplay.PreferImmediateTransition);
        Assert.True(autoplay.IsEnabled);

        // 5. Post-video suggestions (watchNextEndScreenRenderer)
        var afterVideo = Assert.IsType<PostVideoSuggestions>(suggestions.AfterVideo);
        Assert.Equal("You may also like", afterVideo.Title);
        Assert.Equal(3, afterVideo.Items.Count);

        var avVideo = Assert.IsType<SuggestedVideo>(afterVideo.Items[0]);
        Assert.Equal("yE9v9rt6ziw", avVideo.Video.Id.Value);
        Assert.Equal("After Video Mix Track", avVideo.Video.Title);
        Assert.Equal(TimeSpan.FromSeconds(245), avVideo.Video.Duration);
        Assert.Equal("Music Channel", avVideo.Video.Channel.Title);
        Assert.Equal("UCabcdefghijklmnopqrstuv", avVideo.Video.Channel.Id.Value);
        Assert.Equal(420_000, avVideo.Video.Statistics.ViewCount);
        Assert.Equal("3 weeks ago", avVideo.Video.PublishedText);
        Assert.Equal("RDeyZEqSPeMwg", avVideo.PlaylistId?.Value);

        var avPlaylist = Assert.IsType<SuggestedPlaylist>(afterVideo.Items[1]);
        Assert.Equal("PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u", avPlaylist.Playlist.Id.Value);
        Assert.Equal("After Video Course", avPlaylist.Playlist.Title);
        Assert.Equal(42, avPlaylist.Playlist.ItemCount);
        Assert.Equal("Course Author", avPlaylist.Playlist.Author?.Title);
        Assert.Equal("rlI0ucCfCMs", avPlaylist.EntryVideoId?.Value);
        Assert.Equal(PlaylistKind.Standard, avPlaylist.Playlist.Kind);

        var avMix = Assert.IsType<SuggestedPlaylist>(afterVideo.Items[2]);
        Assert.Equal("RDdQw4w9WgXcQ", avMix.Playlist.Id.Value);
        Assert.Equal(PlaylistKind.Mix, avMix.Playlist.Kind);
        Assert.Equal("dQw4w9WgXcQ", avMix.EntryVideoId?.Value);

        Assert.Single(afterVideo.Videos);
        Assert.Equal("yE9v9rt6ziw", afterVideo.Videos.Single().Id.Value);
        Assert.Equal(2, afterVideo.Playlists.Count());

        // 6. Sidebar suggestions (ads skipped, lockups + classics + shelves + filters + continuation)
        var sidebar = suggestions.Sidebar;
        Assert.Equal(11, sidebar.Items.Count);
        Assert.True(sidebar.HasMore);
        Assert.NotNull(sidebar.Next);
        // Chip continuations and shelf-internal continuations MUST NOT overwrite sidebar pagination token
        Assert.Equal("sidebar-page-2-token", sidebar.Next!.Token);
        Assert.Equal("sidebar-trk-2", sidebar.Next.TrackingParams);
        Assert.Equal(SourceVideoId.Value, sidebar.Next.VideoId);
        Assert.Equal("All", sidebar.Next.FilterTitle);

        // Lockup items
        var lockupVideo = Assert.IsType<SuggestedVideo>(sidebar.Items[0]);
        Assert.Equal("CTUqmUHvd2Y", lockupVideo.Video.Id.Value);
        Assert.Equal("Modern Lockup Video", lockupVideo.Video.Title);
        Assert.False(lockupVideo.Video.IsShort);
        Assert.Equal("RDeyZEqSPeMwg", lockupVideo.PlaylistId?.Value);
        Assert.Null(lockupVideo.ShelfTitle);

        var lockupShort = Assert.IsType<SuggestedVideo>(sidebar.Items[1]);
        Assert.Equal("TlB_eWDSMt4", lockupShort.Video.Id.Value);
        Assert.True(lockupShort.Video.IsShort);

        var lockupPlaylist = Assert.IsType<SuggestedPlaylist>(sidebar.Items[2]);
        Assert.Equal("PL1234567890abcdef1234567890abcdef", lockupPlaylist.Playlist.Id.Value);
        Assert.Equal("Modern Lockup Playlist", lockupPlaylist.Playlist.Title);
        Assert.Equal(18, lockupPlaylist.Playlist.ItemCount);
        Assert.Equal("y1px8hBl7zg", lockupPlaylist.EntryVideoId?.Value);

        var lockupMix = Assert.IsType<SuggestedPlaylist>(sidebar.Items[3]);
        Assert.Equal("RDdQw4w9WgXcQ", lockupMix.Playlist.Id.Value);
        Assert.Equal(PlaylistKind.Mix, lockupMix.Playlist.Kind);
        Assert.Equal("M7lc1UVf-VE", lockupMix.EntryVideoId?.Value);

        // Classic renderers
        var compactVideo = Assert.IsType<SuggestedVideo>(sidebar.Items[4]);
        Assert.Equal("9bZkp7q19f0", compactVideo.Video.Id.Value);
        Assert.Equal("Classic Compact Video", compactVideo.Video.Title);
        Assert.Equal("PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u", compactVideo.PlaylistId?.Value);

        var compactPlaylist = Assert.IsType<SuggestedPlaylist>(sidebar.Items[5]);
        Assert.Equal("PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u", compactPlaylist.Playlist.Id.Value);
        Assert.Equal("fJ9rUzIMcZQ", compactPlaylist.EntryVideoId?.Value);

        var compactRadio = Assert.IsType<SuggestedPlaylist>(sidebar.Items[6]);
        Assert.Equal("RDeyZEqSPeMwg", compactRadio.Playlist.Id.Value);
        Assert.Equal(PlaylistKind.Mix, compactRadio.Playlist.Kind);
        Assert.Equal("RgKAFK5djSk", compactRadio.EntryVideoId?.Value);

        var compactMovie = Assert.IsType<SuggestedVideo>(sidebar.Items[7]);
        Assert.Equal("kJQP7kiw5Fk", compactMovie.Video.Id.Value);
        Assert.Equal("Classic Compact Movie", compactMovie.Video.Title);
        Assert.Equal(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(45), compactMovie.Video.Duration);

        // Grouped shelves: reelShelfRenderer (reelItemRenderer + shortsLockupViewModel) & gridShelfViewModel
        var reelItem = Assert.IsType<SuggestedVideo>(sidebar.Items[8]);
        Assert.Equal("JGwWNGJdvx8", reelItem.Video.Id.Value);
        Assert.Equal("Legacy Reel Short", reelItem.Video.Title);
        Assert.True(reelItem.Video.IsShort);
        Assert.Equal("Related Shorts", reelItem.ShelfTitle);

        var shortsLockup = Assert.IsType<SuggestedVideo>(sidebar.Items[9]);
        Assert.Equal("OPf0YbXqDm0", shortsLockup.Video.Id.Value);
        Assert.Equal("Modern Shelf Short", shortsLockup.Video.Title);
        Assert.True(shortsLockup.Video.IsShort);
        Assert.Equal(2_400_000, shortsLockup.Video.Statistics.ViewCount);
        Assert.Equal("Related Shorts", shortsLockup.ShelfTitle);

        var gridShelfItem = Assert.IsType<SuggestedVideo>(sidebar.Items[10]);
        Assert.Equal("60ItHLz5WEA", gridShelfItem.Video.Id.Value);
        Assert.Equal("Grid Shelf Short", gridShelfItem.Video.Title);
        Assert.True(gridShelfItem.Video.IsShort);
        Assert.Equal("More Shorts For You", gridShelfItem.ShelfTitle);

        // Helpers
        Assert.Equal(7, sidebar.Videos.Count());
        Assert.Equal(4, sidebar.Playlists.Count());

        // Filter chips
        Assert.Equal(3, sidebar.Filters.Count);
        Assert.Equal("All", sidebar.Filters[0].Title);
        Assert.True(sidebar.Filters[0].IsSelected);
        Assert.Null(sidebar.Filters[0].Target.Value.ContinuationToken);
        Assert.Equal(SourceVideoId, sidebar.Filters[0].Target.Value.VideoId);

        Assert.Equal("From Veritasium", sidebar.Filters[1].Title);
        Assert.False(sidebar.Filters[1].IsSelected);
        Assert.Equal("chip-token-creator", sidebar.Filters[1].Target.Value.ContinuationToken);

        Assert.Equal("Physics", sidebar.Filters[2].Title);
        Assert.False(sidebar.Filters[2].IsSelected);
        Assert.Equal("chip-token-physics", sidebar.Filters[2].Target.Value.ContinuationToken);
    }

    [Fact]
    public void AutoplayFallsBackToTwoColumnSetsAndEnrichesFromSidebar()
    {
        const string nextJson = """
            {
              "playerOverlays": {
                "playerOverlayRenderer": {
                  "autonavToggle": { "autoplaySwitchButtonRenderer": { "enabled": false } }
                }
              },
              "contents": {
                "twoColumnWatchNextResults": {
                  "autoplay": {
                    "autoplay": {
                      "countDownSecs": 8,
                      "sets": [
                        {
                          "mode": "SHUFFLE",
                          "autoplayVideo": { "watchEndpoint": { "videoId": "9bZkp7q19f0" } }
                        },
                        {
                          "mode": "NORMAL",
                          "autoplayVideo": {
                            "watchEndpoint": {
                              "videoId": "CTUqmUHvd2Y",
                              "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u",
                              "index": 2,
                              "startTimeSeconds": 18
                            }
                          }
                        }
                      ]
                    }
                  },
                  "secondaryResults": {
                    "secondaryResults": {
                      "results": [
                        {
                          "compactVideoRenderer": {
                            "videoId": "CTUqmUHvd2Y",
                            "title": { "simpleText": "Enriched From Sidebar" },
                            "longBylineText": {
                              "runs": [
                                {
                                  "text": "Sidebar Author",
                                  "navigationEndpoint": { "browseEndpoint": { "browseId": "UCHnyfMqiRRG1u-2MsSQLbXA" } }
                                }
                              ]
                            },
                            "lengthText": { "simpleText": "9:15" },
                            "viewCountText": { "simpleText": "320K views" }
                          }
                        }
                      ]
                    }
                  }
                }
              }
            }
            """;

        using var doc = JsonDocument.Parse(nextJson);
        var autoplay = Assert.IsType<AutoplaySuggestion>(VideoSuggestionsParser.ParseAutoplay(doc.RootElement, SourceVideoId));

        Assert.Equal("CTUqmUHvd2Y", autoplay.Video.Id.Value);
        Assert.Equal("Enriched From Sidebar", autoplay.Video.Title);
        Assert.Equal("Sidebar Author", autoplay.Video.Channel.Title);
        Assert.Equal("UCHnyfMqiRRG1u-2MsSQLbXA", autoplay.Video.Channel.Id.Value);
        Assert.Equal(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(15), autoplay.Video.Duration);
        Assert.Equal(320_000, autoplay.Video.Statistics.ViewCount);
        Assert.Equal(TimeSpan.FromSeconds(8), autoplay.Countdown);
        Assert.Null(autoplay.FullscreenCountdown);
        Assert.Equal("PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u", autoplay.PlaylistId?.Value);
        Assert.Equal(2, autoplay.PlaylistIndex);
        Assert.Equal(TimeSpan.FromSeconds(18), autoplay.StartOffset);
        Assert.False(autoplay.IsEnabled);
    }

    [Fact]
    public void AutoplayFallsBackToLegacyCompactAutoplayRenderer()
    {
        const string nextJson = """
            {
              "contents": {
                "twoColumnWatchNextResults": {
                  "secondaryResults": {
                    "secondaryResults": {
                      "results": [
                        {
                          "compactAutoplayRenderer": {
                            "contents": [
                              {
                                "compactVideoRenderer": {
                                  "videoId": "dQw4w9WgXcQ",
                                  "title": { "simpleText": "Legacy Compact Autoplay Video" },
                                  "lengthText": { "simpleText": "3:33" }
                                }
                              }
                            ]
                          }
                        }
                      ]
                    }
                  }
                }
              }
            }
            """;

        using var doc = JsonDocument.Parse(nextJson);
        var autoplay = Assert.IsType<AutoplaySuggestion>(VideoSuggestionsParser.ParseAutoplay(doc.RootElement, SourceVideoId));

        Assert.Equal("dQw4w9WgXcQ", autoplay.Video.Id.Value);
        Assert.Equal("Legacy Compact Autoplay Video", autoplay.Video.Title);
        Assert.Equal(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(33), autoplay.Video.Duration);
        Assert.Null(autoplay.Countdown);
    }

    [Fact]
    public void SidebarContinuationParsesAppendReloadAndLegacyShapes()
    {
        const string appendJson = """
            {
              "onResponseReceivedEndpoints": [
                {
                  "appendContinuationItemsAction": {
                    "continuationItems": [
                      {
                        "compactVideoRenderer": {
                          "videoId": "CevxZvSJLk8",
                          "title": { "simpleText": "Appended Page Video" }
                        }
                      },
                      {
                        "continuationItemRenderer": {
                          "trackingParams": "trk-append-next",
                          "continuationEndpoint": {
                            "continuationCommand": { "token": "next-from-append" }
                          }
                        }
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using (var appendDoc = JsonDocument.Parse(appendJson))
        {
            var page = VideoSuggestionsParser.ParseSidebarContinuation(appendDoc.RootElement, SourceVideoId.Value, "Physics");
            var item = Assert.IsType<SuggestedVideo>(Assert.Single(page.Items));
            Assert.Equal("CevxZvSJLk8", item.Video.Id.Value);
            Assert.Equal("Appended Page Video", item.Video.Title);
            Assert.NotNull(page.Next);
            Assert.Equal("next-from-append", page.Next!.Token);
            Assert.Equal("trk-append-next", page.Next.TrackingParams);
            Assert.Equal(SourceVideoId.Value, page.Next.VideoId);
            Assert.Equal("Physics", page.Next.FilterTitle);
        }

        const string reloadJson = """
            {
              "onResponseReceivedEndpoints": [
                {
                  "reloadContinuationItemsCommand": {
                    "continuationItems": [
                      {
                        "lockupViewModel": {
                          "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
                          "contentId": "YQHsXMglC9A",
                          "metadata": {
                            "lockupMetadataViewModel": {
                              "title": { "content": "Reloaded Filter Video" }
                            }
                          }
                        }
                      },
                      {
                        "continuationItemRenderer": {
                          "continuationEndpoint": {
                            "continuationCommand": { "token": "next-from-reload" }
                          }
                        }
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using (var reloadDoc = JsonDocument.Parse(reloadJson))
        {
            var page = VideoSuggestionsParser.ParseSidebarContinuation(reloadDoc.RootElement, SourceVideoId.Value, "From creator");
            var item = Assert.IsType<SuggestedVideo>(Assert.Single(page.Items));
            Assert.Equal("YQHsXMglC9A", item.Video.Id.Value);
            Assert.Equal("Reloaded Filter Video", item.Video.Title);
            Assert.Equal("next-from-reload", page.Next?.Token);
            Assert.Equal("From creator", page.Next?.FilterTitle);
        }

        const string legacyJson = """
            {
              "continuationContents": {
                "watchNextSecondaryResultsContinuation": {
                  "results": [
                    {
                      "compactVideoRenderer": {
                        "videoId": "09R8_2nJtjg",
                        "title": { "simpleText": "Legacy Continuation Video" }
                      }
                    }
                  ],
                  "continuations": [
                    {
                      "nextContinuationData": {
                        "continuation": "next-from-legacy",
                        "clickTrackingParams": "trk-legacy"
                      }
                    }
                  ]
                }
              }
            }
            """;

        using (var legacyDoc = JsonDocument.Parse(legacyJson))
        {
            var page = VideoSuggestionsParser.ParseSidebarContinuation(legacyDoc.RootElement, SourceVideoId.Value, null);
            var item = Assert.IsType<SuggestedVideo>(Assert.Single(page.Items));
            Assert.Equal("09R8_2nJtjg", item.Video.Id.Value);
            Assert.Equal("Legacy Continuation Video", item.Video.Title);
            Assert.NotNull(page.Next);
            Assert.Equal("next-from-legacy", page.Next!.Token);
            Assert.Equal("trk-legacy", page.Next.TrackingParams);
        }
    }

    [Fact]
    public void ShortsLinkedVideoParsesRelatedVideoRendererAndMultiFormatLink()
    {
        const string relatedRendererJson = """
            {
              "overlay": {
                "reelPlayerOverlayRenderer": {
                  "relatedVideo": {
                    "reelRelatedVideoRenderer": {
                      "title": { "simpleText": "Watch Full Documentary" },
                      "thumbnail": {
                        "thumbnails": [{ "url": "https://i.ytimg.com/vi/2Vv-BfVoq4g/hqdefault.jpg", "width": 480, "height": 360 }]
                      },
                      "navigationEndpoint": {
                        "watchEndpoint": { "videoId": "2Vv-BfVoq4g" }
                      }
                    }
                  }
                }
              }
            }
            """;

        using (var doc = JsonDocument.Parse(relatedRendererJson))
        {
            var link = Assert.IsType<RelatedVideoLink>(VideoSuggestionsParser.ParseLinkedVideo(doc.RootElement));
            Assert.Equal("2Vv-BfVoq4g", link.VideoId.Value);
            Assert.Equal("Watch Full Documentary", link.Title);
            Assert.Equal("https://www.youtube.com/watch?v=2Vv-BfVoq4g", link.Url.AbsoluteUri);
            Assert.Single(link.Thumbnails);
        }

        const string multiFormatJson = """
            {
              "playerOverlays": {
                "reelPlayerOverlayRenderer": {
                  "multiFormatLink": {
                    "reelMultiFormatLinkViewModel": {
                      "title": { "content": "Full Long-Form Episode" },
                      "command": {
                        "innertubeCommand": {
                          "watchEndpoint": { "videoId": "CTUqmUHvd2Y" }
                        }
                      }
                    }
                  }
                }
              }
            }
            """;

        using (var doc = JsonDocument.Parse(multiFormatJson))
        {
            var link = Assert.IsType<RelatedVideoLink>(VideoSuggestionsParser.ParseLinkedVideo(doc.RootElement));
            Assert.Equal("CTUqmUHvd2Y", link.VideoId.Value);
            Assert.Equal("Full Long-Form Episode", link.Title);
            Assert.Equal("https://www.youtube.com/watch?v=CTUqmUHvd2Y", link.Url.AbsoluteUri);
        }

        const string multiFormatDirectCommandJson = """
            {
              "playerOverlays": {
                "reelPlayerOverlayRenderer": {
                  "multiFormatLink": {
                    "reelMultiFormatLinkRenderer": {
                      "title": { "simpleText": "Linked Short" },
                      "command": {
                        "reelWatchEndpoint": { "videoId": "TlB_eWDSMt4" }
                      }
                    }
                  }
                }
              }
            }
            """;

        using (var doc = JsonDocument.Parse(multiFormatDirectCommandJson))
        {
            var link = Assert.IsType<RelatedVideoLink>(VideoSuggestionsParser.ParseLinkedVideo(doc.RootElement));
            Assert.Equal("TlB_eWDSMt4", link.VideoId.Value);
            Assert.Equal("Linked Short", link.Title);
            Assert.Equal("https://www.youtube.com/shorts/TlB_eWDSMt4", link.Url.AbsoluteUri);
        }
    }

    [Fact]
    public void GetActiveAtUnifiesCardsTeasersEndScreenAndFeaturedPromotions()
    {
        using var playerDoc = JsonDocument.Parse(FullPlayerJson);
        using var nextDoc = JsonDocument.Parse(FullNextJson);

        var suggestions = VideoSuggestionsParser.Parse(SourceVideoId, playerDoc.RootElement, nextDoc.RootElement);

        // At 0s: nothing is active (card starts at 10s, watermark starts at 5s, end screen starts at 580s)
        var atZero = suggestions.GetActiveAt(TimeSpan.Zero);
        Assert.False(atZero.HasAny);
        Assert.Empty(atZero.ActiveCards);
        Assert.Empty(atZero.ScheduledTeasers);
        Assert.Empty(atZero.EndScreenElements);
        Assert.Empty(atZero.FeaturedPromotions);

        // At 13s: card active (10-15s), teaser scheduled (10-18s), featuredVideo (12-22s) + featuredChannel (5-595s)
        var at13 = suggestions.GetActiveAt(TimeSpan.FromSeconds(13));
        Assert.True(at13.HasAny);
        Assert.Equal(TimeSpan.FromSeconds(13), at13.Position);
        Assert.Single(at13.ActiveCards);
        Assert.Single(at13.ScheduledTeasers);
        Assert.Empty(at13.EndScreenElements);
        Assert.Equal(2, at13.FeaturedPromotions.Count);

        // At 16s: card cue ended at 15s, teaser still scheduled until 18s
        var at16 = suggestions.GetActiveAt(TimeSpan.FromSeconds(16));
        Assert.True(at16.HasAny);
        Assert.Empty(at16.ActiveCards);
        Assert.Single(at16.ScheduledTeasers);

        // At 590s: both end screen elements active (580-600s, 585-600s) + both channel promotions active
        var at590 = suggestions.GetActiveAt(TimeSpan.FromSeconds(590));
        Assert.True(at590.HasAny);
        Assert.Empty(at590.ActiveCards);
        Assert.Empty(at590.ScheduledTeasers);
        Assert.Equal(2, at590.EndScreenElements.Count);
        Assert.Equal(2, at590.FeaturedPromotions.Count);
    }

    [Fact]
    public void RelatedSuggestionsContinuationRoundTripsAndRejectsWrongRouteOrMalformed()
    {
        var original = new RelatedSuggestionsContinuation(
            token: "page-2-server-token",
            videoId: SourceVideoId.Value,
            filterTitle: "From Veritasium",
            trackingParams: "trk-xyz");

        var exported = original.Export();
        var imported = RelatedSuggestionsContinuation.Import(exported);

        Assert.Equal(original.Token, imported.Token);
        Assert.Equal(original.VideoId, imported.VideoId);
        Assert.Equal(original.FilterTitle, imported.FilterTitle);
        Assert.Equal(original.TrackingParams, imported.TrackingParams);

        // Wrong route rejection
        var wrongRouteExported = new SearchContinuation("tok-search", "physics", SearchKind.Video).Export();
        Assert.Throws<FormatException>(() => RelatedSuggestionsContinuation.Import(wrongRouteExported));

        // Null / malformed rejection
        Assert.Throws<ArgumentNullException>(() => RelatedSuggestionsContinuation.Import(null!));
        Assert.Throws<FormatException>(() => RelatedSuggestionsContinuation.Import(string.Empty));
        Assert.Throws<FormatException>(() => RelatedSuggestionsContinuation.Import("   "));
        Assert.Throws<FormatException>(() => RelatedSuggestionsContinuation.Import("not!valid@base64url"));

        var validBase64NotJson = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("not-json"));
        Assert.Throws<FormatException>(() => RelatedSuggestionsContinuation.Import(validBase64NotJson));

        var missingTokenJson = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"v":1,"r":"video_related"}"""));
        Assert.Throws<FormatException>(() => RelatedSuggestionsContinuation.Import(missingTokenJson));
    }
}
